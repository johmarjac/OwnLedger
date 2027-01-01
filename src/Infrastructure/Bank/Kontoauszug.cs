using System.Globalization;
using System.Text;
using OwnLedger.Application;
using OwnLedger.Application.Bank;
using OwnLedger.Domain;

namespace OwnLedger.Infrastructure.Bank;

/// <summary>Liest die CSV-Dateien der Banken. Ein gemeinsames Format gibt es nicht, deshalb wird vorsichtig geraten und der Benutzer bestätigt.</summary>
internal static class Kontoauszug
{
    private static readonly string[] Datumsformate = ["d.M.yyyy", "d.M.yy", "yyyy-M-d", "d/M/yyyy", "yyyyMMdd", "d-M-yyyy"];

    public static CsvTabelle Lesen(byte[] datei)
    {
        if (datei.AsSpan().StartsWith("%PDF"u8)) throw new FachlicherFehler("Aus einer PDF-Datei lassen sich keine Umsätze einlesen. Exportiere den Kontoauszug bitte als Excel- oder CSV-Datei.");
        if (datei.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xD0, 0xCF, 0x11, 0xE0])) throw new FachlicherFehler("Das ist eine Datei im alten Excel-Format. Speichere sie bitte als XLSX oder CSV.");
        if (Xlsx.Lesen(datei) is { } blaetter) return Beste(blaetter);
        if (Camt.Lesen(datei) is { } camt) return camt.Zeilen.Count > 0 ? camt : throw new FachlicherFehler("Dieser Kontoauszug enthält keine gebuchten Umsätze.");
        var text = Entschluesseln(datei);
        return Beste(";,\t".Select(trenner => Zerlegen(text, trenner)));
    }

    /// <summary>Wählt unter mehreren Lesarten oder Tabellenblättern die, in der Datum und Betrag am besten erkennbar sind.</summary>
    private static CsvTabelle Beste(IEnumerable<List<List<string>>> lesarten)
    {
        CsvTabelle? beste = null;
        foreach (var zeilen in lesarten)
        {
            // Über der Kopfzeile stehen oft Kontonummer und Saldo. Die Kopfzeile ist die erste, in der Datum und Betrag erkennbar sind.
            var kopf = zeilen.FindIndex(z => z.Count >= 3 && Raten(z).Vollstaendig);
            if (kopf < 0) kopf = zeilen.FindIndex(z => z.Count(f => f.Length > 0) >= 3);
            if (kopf < 0) continue;
            var spalten = zeilen[kopf];
            var tabelle = new CsvTabelle(spalten, [.. zeilen.Skip(kopf + 1).Where(z => z.Count >= Math.Min(3, spalten.Count) && z.Any(f => f.Length > 0))]);
            if (beste is null || (Raten(spalten).Vollstaendig, spalten.Count).CompareTo((Raten(beste.Spalten).Vollstaendig, beste.Spalten.Count)) > 0) beste = tabelle;
        }
        if (beste is null || beste.Zeilen.Count == 0) throw new FachlicherFehler("In dieser Datei sind keine Umsätze zu erkennen. Exportiere sie bei deiner Bank bitte als Excel (XLSX), CSV oder CAMT.053.");
        return beste;
    }

    public static Spaltenzuordnung Raten(IReadOnlyList<string> spalten)
    {
        var namen = spalten.Select(s => s.ToLower(CultureInfo.GetCultureInfo("de-DE")).Trim()).ToList();
        // Genaue Namen gehen vor Namensteilen, frühere Wörter vor späteren.
        int? finde(params string[] woerter)
        {
            foreach (var w in woerter) if (namen.IndexOf(w) is >= 0 and var i) return i;
            foreach (var w in woerter) if (namen.FindIndex(n => n.StartsWith(w, StringComparison.Ordinal)) is >= 0 and var i) return i;
            return null;
        }
        int? genau(params string[] woerter) => woerter.Select(w => namen.IndexOf(w)).Where(i => i >= 0).Select(i => (int?)i).FirstOrDefault();
        var gebuehr = genau("gebühr", "gebühren", "gebuehr", "entgelt", "fee", "fees");
        var ausgang = finde("soll", "belastung", "ausgang", "geldausgang", "ausgehend", "money out", "lastschrift");
        var eingang = finde("haben", "gutschrift", "eingang", "geldeingang", "eingehend", "money in");
        // Steht die Gebühr daneben, zählt der volle Betrag. „Netto“ hätte sie schon abgezogen.
        var betrag = (gebuehr is null ? null : genau("brutto", "gross")) ?? finde("betrag", "umsatz", "netto", "amount");
        var kennzeichen = finde("soll/haben", "s/h", "+/-");
        if (kennzeichen is not null && ausgang == kennzeichen) ausgang = null;
        if (betrag is not null) (ausgang, eingang) = (null, null);
        if (eingang == ausgang) eingang = null;
        // Revolut nennt den Zahlungspartner nur in der Beschreibung.
        var abschluss = genau("completed date", "datum des abschlusses", "abschlussdatum");
        return new(abschluss ?? finde("buchungstag", "buchungsdatum", "buchung", "datum", "valuta", "wertstellung", "date"), betrag, betrag is null ? null : kennzeichen, ausgang, eingang,
            finde("name zahlungsbeteiligter", "beguenstigter/zahlungspflichtiger", "begünstigter/zahlungspflichtiger", "auftraggeber/empfänger", "auftraggeber / begünstigter", "zahlungsempfänger*in", "zahlungsempfänger", "empfänger", "auftraggeber", "begünstigter", "beguenstigter", "gegenpartei", "partner name", "name", "payee") ?? (abschluss is null ? null : genau("description", "beschreibung")),
            finde("iban zahlungsbeteiligter", "kontonummer/iban", "gegenkonto iban", "partner iban", "iban", "kontonummer"),
            finde("verwendungszweck", "zweck", "buchungstext", "beschreibung", "betreff", "payment reference", "reference", "description"),
            gebuehr, genau("währung", "waehrung", "currency"), genau("status", "state"));
    }

    public static IReadOnlyList<Kontoumsatz> Umwandeln(CsvTabelle t, Spaltenzuordnung z)
    {
        if (!z.Vollstaendig) throw new FachlicherFehler("Bitte ordne mindestens das Datum und den Betrag zu.");
        var tage = t.Zeilen.Select(r => Feld(r, z.Tag)).ToList();
        var umsaetze = new List<Kontoumsatz>();
        // Punkt oder Komma als Dezimalzeichen gilt für die ganze Datei, sonst wäre „1.234“ zweideutig.
        var punkt = Dezimalpunkt(t.Zeilen.SelectMany(r => new[] { Feld(r, z.Betrag), Feld(r, z.Ausgang), Feld(r, z.Eingang), Feld(r, z.Gebuehr) }));
        // PayPal schreibt Gebühren mit Minus und Erstattungen mit Plus, Revolut Gebühren ohne Vorzeichen.
        var gebuehrMitVorzeichen = t.Zeilen.Any(r => Zahl(Feld(r, z.Gebuehr)).Contains('-'));
        for (var nr = 0; nr < t.Zeilen.Count; nr++)
        {
            var r = t.Zeilen[nr];
            if (!Zaehlt(r, z)) continue;
            var betraege = new[] { Feld(r, z.Betrag), Feld(r, z.Ausgang), Feld(r, z.Eingang) };
            if (tage[nr].Length == 0 || betraege.All(b => b.Length == 0)) continue;
            FachlicherFehler fehler(string was) => new($"Zeile {nr + 1}: {was} ist nicht lesbar. Bitte prüfe die Zuordnung der Spalten.");
            if (!Datum(tage[nr], out var tag) || tag.Year is < 2000 or > 2100) throw fehler($"Das Datum „{tage[nr]}“");
            decimal lesen(string text) => text.Length == 0 ? 0 : Betrag(text, punkt) ?? throw fehler($"Der Betrag „{text}“");
            var betrag = lesen(betraege[0]);
            if (z.Kennzeichen is not null) betrag = Feld(r, z.Kennzeichen).ToUpperInvariant() is "S" or "SOLL" or "-" ? -Math.Abs(betrag) : Math.Abs(betrag);
            betrag += Math.Abs(lesen(betraege[2])) - Math.Abs(lesen(betraege[1]));
            var (partner, zweck) = (Feld(r, z.Partner), Feld(r, z.Zweck));
            if (betrag != 0) umsaetze.Add(new(tag, Geldbetrag.AusEuro(betrag), partner, Domain.Stammdaten.Pruefziffern.OhneLeerzeichen(Feld(r, z.Iban)), zweck));
            var gebuehr = lesen(Feld(r, z.Gebuehr));
            // Immer derselbe Partner, damit die App die Kategorie vom letzten Mal vorschlagen kann.
            if (gebuehr != 0) umsaetze.Add(new(tag, Geldbetrag.AusEuro(gebuehrMitVorzeichen ? gebuehr : -gebuehr), "Gebühr", "", partner.Length > 0 ? partner : zweck));
        }
        return umsaetze;
    }

    private static bool Datum(string text, out DateOnly tag)
    {
        if (DateOnly.TryParseExact(text.Split(' ', 'T')[0], Datumsformate, CultureInfo.InvariantCulture, DateTimeStyles.None, out tag)) return true;
        // Mit ausgeschriebenem Monat, wie „15. März 2026“ oder „Mar 15, 2026“.
        foreach (var sprache in (string[])["de-DE", ""])
            if (DateTime.TryParseExact(text, Monatsformate, CultureInfo.GetCultureInfo(sprache), DateTimeStyles.AllowWhiteSpaces, out var zeit)) { tag = DateOnly.FromDateTime(zeit); return true; }
        return false;
    }

    private static readonly string[] Monatsformate = [.. from tag in (string[])["d. MMM yyyy", "d. MMMM yyyy", "d MMM yyyy", "d MMMM yyyy", "MMM d, yyyy", "MMMM d, yyyy"] from zeit in (string[])["", " H:mm", ", H:mm", " H:mm:ss"] select tag + zeit];

    private static readonly string[] NichtAusgefuehrt = ["pending", "reverted", "declined", "failed", "canceled", "cancelled", "denied", "ausstehend", "rückgängig gemacht", "abgelehnt", "fehlgeschlagen", "storniert", "abgebrochen", "nicht abgeschlossen"];

    /// <summary>False bei fremder Währung und bei Zahlungen, die nicht oder noch nicht ausgeführt sind.</summary>
    public static bool Zaehlt(IReadOnlyList<string> zeile, Spaltenzuordnung z) =>
        Feld(zeile, z.Waehrung).ToUpperInvariant() is "" or "EUR" or "EURO" or "€" && !NichtAusgefuehrt.Contains(Feld(zeile, z.Status).ToLowerInvariant());

    private static string Feld(IReadOnlyList<string> zeile, int? spalte) => spalte is { } i && i < zeile.Count ? string.Join(' ', zeile[i].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) : "";

    private static string Zahl(string text) => new(text.Replace('\u2212', '-').Where(c => char.IsAsciiDigit(c) || c is '.' or ',' or '-' or '+').ToArray());

    private static bool Dezimalpunkt(IEnumerable<string> betraege)
    {
        var alle = betraege.Select(Zahl).ToList();
        // Ein Komma mit zwei Stellen am Ende entscheidet für die deutsche Schreibweise, ein Punkt für die englische.
        var deutsch = alle.Count(b => b.TrimEnd('-', '+') is var x && x.Length > 2 && x[^3] == ',' || (x.Length > 1 && x[^2] == ','));
        var englisch = alle.Count(b => b.TrimEnd('-', '+') is var x && x.Length > 2 && x[^3] == '.' || (x.Length > 1 && x[^2] == '.'));
        return englisch > deutsch;
    }

    private static decimal? Betrag(string text, bool punkt)
    {
        var t = Zahl(text);
        var minus = t.Contains('-');
        t = t.Trim('-', '+').Replace(punkt ? "," : ".", "");
        if (!punkt) t = t.Replace(',', '.');
        return decimal.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var wert) && wert < 1_000_000_000m && decimal.Round(wert, 2) == wert ? minus ? -wert : wert : null;
    }

    private static string Entschluesseln(byte[] datei)
    {
        if (datei.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE])) return Encoding.Unicode.GetString(datei, 2, datei.Length - 2);
        try { return new UTF8Encoding(false, true).GetString(datei).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException) { return CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetString(datei); }
    }

    /// <summary>CSV nach RFC 4180: Felder in Anführungszeichen dürfen Trennzeichen und Zeilenumbrüche enthalten.</summary>
    private static List<List<string>> Zerlegen(string text, char trenner)
    {
        var zeilen = new List<List<string>>();
        var zeile = new List<string>();
        var feld = new StringBuilder();
        var zitat = false;
        void feldEnde() { zeile.Add(feld.ToString().Trim()); feld.Clear(); }
        void zeilenEnde() { feldEnde(); zeilen.Add(zeile); zeile = []; }
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (zitat)
            {
                if (c != '"') feld.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') { feld.Append('"'); i++; }
                else zitat = false;
            }
            else if (c == '"' && string.IsNullOrWhiteSpace(feld.ToString())) { feld.Clear(); zitat = true; }
            else if (c == trenner) feldEnde();
            else if (c == '\n') zeilenEnde();
            else if (c != '\r') feld.Append(c);
        }
        if (feld.Length > 0 || zeile.Count > 0) zeilenEnde();
        return zeilen;
    }
}
