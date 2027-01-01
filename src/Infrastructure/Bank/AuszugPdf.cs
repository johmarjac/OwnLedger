using System.Globalization;
using System.Text.RegularExpressions;
using OwnLedger.Application;
using OwnLedger.Application.Bank;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Exceptions;

namespace OwnLedger.Infrastructure.Bank;

/// <summary>
/// Liest Kontoauszüge im PDF-Format, die Text enthalten. Ein PDF kennt keine Tabellen, nur Wörter an Stellen auf der Seite.
/// Ein Umsatz ist deshalb eine Zeile, die mit einem Datum beginnt und mit Beträgen endet. Steht ein Kontostand dabei, wird nachgerechnet.
/// </summary>
internal static partial class AuszugPdf
{
    private const int HoechstensSeiten = 500, HoechstensZusatzzeilen = 5;
    private const double Nah = 6;

    internal sealed record Wort(string Text, double Links, double Rechts);
    internal sealed record Zeile(double Hoehe, List<Wort> Worte)
    {
        public string Text => string.Join(' ', Worte.Select(w => w.Text));
    }
    private sealed record Wert(decimal Zahl, int? Vorzeichen, string Waehrung, double Links, double Rechts);

    private sealed class Umsatz
    {
        public required DateOnly Tag { get; init; }
        public required List<string> Text { get; init; }
        public required double TextLinks { get; init; }
        public required List<Wert> Werte { get; init; }
        public required int Abschnitt { get; init; }
        public required bool Ausgefuehrt { get; init; }
        public required int? Kopfzeichen { get; init; }
        public Wert Betrag { get; set; } = null!;
        public decimal? Saldo { get; set; }
        public int? Vorzeichen { get; set; }
    }

    public static CsvTabelle Lesen(byte[] datei)
    {
        List<List<Zeile>> seiten;
        try
        {
            using var pdf = PdfDocument.Open(datei);
            seiten = [.. pdf.GetPages().Take(HoechstensSeiten).Select(Zeilen)];
        }
        catch (PdfDocumentEncryptedException) { throw new FachlicherFehler("Dieses PDF ist mit einem Kennwort geschützt. Speichere es bitte ohne Kennwort."); }
        // PdfPig wirft bei beschädigten Dateien die verschiedensten Ausnahmen.
        catch (Exception e) when (e is not OutOfMemoryException) { throw new FachlicherFehler("Dieses PDF lässt sich nicht lesen.", e); }
        if (seiten.All(s => s.Count == 0)) throw new FachlicherFehler("Dieses PDF enthält nur Bilder und keinen Text. Exportiere den Kontoauszug bitte bei deiner Bank.");

        var (umsaetze, uebrige, abschnitte) = Sammeln(seiten);
        if (umsaetze.Count == 0) throw new FachlicherFehler("In diesem PDF sind keine Umsätze zu erkennen. Exportiere sie bei deiner Bank bitte als Excel (XLSX), CSV oder CAMT.053.");

        // Mit Kontostand stehen in den meisten Zeilen zwei Beträge am Ende, sonst nur einer.
        var mitSaldo = umsaetze.Count(u => u.Werte.Count > 1) * 2 > umsaetze.Count;
        foreach (var u in umsaetze)
        {
            var saldo = mitSaldo && u.Werte.Count > 1;
            u.Betrag = u.Werte[saldo ? ^2 : ^1];
            if (saldo) u.Saldo = u.Werte[^1].Zahl * (u.Werte[^1].Vorzeichen ?? 1);
        }
        var hinweis = VorzeichenBestimmen(umsaetze, uebrige);
        if (abschnitte.Count > 1) hinweis += $" Der Auszug enthält mehrere Abschnitte ({string.Join(", ", abschnitte)}). Prüfe, ob alle zu diesem Konto gehören.";
        return new(["Datum", "Name", "Verwendungszweck", "Betrag", "Währung", "Status"],
            [.. umsaetze.Select(u => (IReadOnlyList<string>)[u.Tag.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), u.Text[0], string.Join(' ', u.Text),
                (u.Betrag.Zahl * u.Vorzeichen!.Value).ToString("0.00", CultureInfo.InvariantCulture), u.Betrag.Waehrung, u.Ausgefuehrt ? "" : "Ausstehend"])], hinweis.Trim());
    }

    internal static List<Zeile> Zeilen(Page seite)
    {
        var zeilen = new List<Zeile>();
        foreach (var w in seite.GetWords().Where(w => !string.IsNullOrWhiteSpace(w.Text)).OrderByDescending(w => w.Letters[0].StartBaseLine.Y))
        {
            var hoehe = w.Letters[0].StartBaseLine.Y;
            if (zeilen.Count == 0 || zeilen[^1].Hoehe - hoehe > 2) zeilen.Add(new(hoehe, []));
            zeilen[^1].Worte.Add(new(w.Text.Normalize(System.Text.NormalizationForm.FormKC).Trim(), w.BoundingBox.Left, w.BoundingBox.Right));
        }
        foreach (var z in zeilen) z.Worte.Sort((a, b) => a.Links.CompareTo(b.Links));
        return zeilen;
    }

    private static (List<Umsatz> Umsaetze, HashSet<decimal> Uebrige, List<string> Abschnitte) Sammeln(List<List<Zeile>> seiten)
    {
        var umsaetze = new List<Umsatz>();
        var uebrige = new HashSet<decimal>();
        var abschnitte = new List<string>();
        var (abschnitt, ausgefuehrt) = (0, true);
        (Wort Aus, Wort Ein)? kopf = null;
        foreach (var seite in seiten)
        {
            Umsatz? letzter = null;
            var (vorher, zusatz) = (0.0, 0);
            foreach (var zeile in seite)
            {
                var (werte, davor) = Endbetraege(zeile.Worte);
                if (Datum(zeile.Worte, out var tag) is > 0 and var n && werte.Count > 0)
                {
                    var text = zeile.Worte.Take(davor).Skip(n).ToList();
                    // Das Datum der Wertstellung steht oft direkt dahinter.
                    if (Datum(text, out _) is > 0 and var m) text = text[m..];
                    var worte = string.Join(' ', text.Select(w => w.Text));
                    if (Saldozeile().IsMatch(worte)) { uebrige.Add(werte[^1].Zahl * (werte[^1].Vorzeichen ?? 1)); letzter = null; continue; }
                    var b = werte[werte.Count > 1 ? ^2 : ^1];
                    umsaetze.Add(letzter = new()
                    {
                        Tag = tag, Text = [worte], TextLinks = text.Count > 0 ? text[0].Links : zeile.Worte[n - 1].Rechts, Werte = werte, Abschnitt = abschnitt, Ausgefuehrt = ausgefuehrt,
                        Kopfzeichen = kopf is not { } k ? null : Abstand(b.Links, b.Rechts, k.Aus.Links, k.Aus.Rechts) < Abstand(b.Links, b.Rechts, k.Ein.Links, k.Ein.Rechts) ? -1 : 1,
                    });
                    (vorher, zusatz) = (zeile.Hoehe, 0);
                    continue;
                }
                var ganze = zeile.Text;
                if (Offen().IsMatch(ganze) || Gebucht().IsMatch(ganze))
                {
                    ausgefuehrt = !Offen().IsMatch(ganze);
                    abschnitt++;
                    if (ausgefuehrt && Gebucht().Match(ganze).Value is var name && !abschnitte.Contains(name)) abschnitte.Add(name);
                    letzter = null;
                }
                else if (Kopf(zeile.Worte) is { } neu) (kopf, letzter) = (neu, null);
                // Empfänger, Karte oder Kurs stehen eingerückt direkt darunter. Fußzeilen beginnen am Rand.
                else if (letzter is not null && zusatz < HoechstensZusatzzeilen && vorher - zeile.Hoehe < 20 && zeile.Worte[0].Links >= letzter.TextLinks - 3)
                {
                    letzter.Text.Add(ganze);
                    (vorher, zusatz) = (zeile.Hoehe, zusatz + 1);
                }
                else
                {
                    letzter = null;
                    foreach (var wort in zeile.Worte) if (AlsWert(wort.Text) is { } w) uebrige.Add(w.Zahl * (w.Vorzeichen ?? 1));
                }
            }
        }
        foreach (var u in umsaetze)
        {
            u.Text.RemoveAll(string.IsNullOrWhiteSpace);
            if (u.Text.Count == 0) u.Text.Add("");
        }
        return (umsaetze, uebrige, abschnitte);
    }

    /// <summary>Der Kontostand verrät, ob Geld kam oder ging. Sonst helfen Vorzeichen, Überschrift und Spalte. Geraten wird nicht.</summary>
    private static string VorzeichenBestimmen(List<Umsatz> alle, HashSet<decimal> uebrige)
    {
        var gebucht = alle.Where(u => u.Ausgefuehrt).ToList();
        // Manche Auszüge beginnen mit dem ältesten Umsatz, andere mit dem neuesten.
        var (aufwaerts, falschAuf) = Nachrechnen(gebucht, neuesteZuerst: false);
        var (abwaerts, falschAb) = Nachrechnen(gebucht, neuesteZuerst: true);
        var (gerechnet, falsch) = abwaerts.Count > aufwaerts.Count ? (abwaerts, falschAb) : (aufwaerts, falschAuf);
        foreach (var (u, zeichen) in gerechnet) u.Vorzeichen = zeichen;

        var mitMinus = gebucht.Any(u => u.Betrag.Vorzeichen == -1);
        foreach (var u in alle.Where(u => u.Vorzeichen is null)) u.Vorzeichen = u.Betrag.Vorzeichen ?? u.Kopfzeichen ?? (mitMinus ? 1 : (int?)null) ?? AusAnfangsstand(u, uebrige);
        var bekannte = gebucht.Where(u => u.Vorzeichen is not null).ToList();
        foreach (var u in alle.Where(u => u.Vorzeichen is null))
        {
            var gleicheSpalte = bekannte.Where(b => Abstand(u.Betrag.Links, u.Betrag.Rechts, b.Betrag.Links, b.Betrag.Rechts) < Nah).Select(b => b.Vorzeichen).Distinct().ToList();
            // Nicht ausgeführte Zahlungen zählen ohnehin nicht.
            u.Vorzeichen = gleicheSpalte.Count == 1 ? gleicheSpalte[0] : !u.Ausgefuehrt ? -1
                : throw new FachlicherFehler($"Beim Umsatz vom {u.Tag:dd.MM.yyyy} über {u.Betrag.Zahl:0.00} ist nicht zu erkennen, ob er ein Eingang oder Ausgang ist. Exportiere den Auszug bitte als Excel (XLSX) oder CSV.");
        }
        if (falsch > 0) return $"Achtung: An {falsch} {(falsch == 1 ? "Stelle" : "Stellen")} passt der Kontostand im Auszug nicht zu den gelesenen Beträgen. Vergleiche sie bitte genau.";
        return gerechnet.Count > 0 ? "Die Beträge passen zu den Kontoständen im Auszug." : "Der Auszug nennt keine Kontostände zum Nachrechnen. Vergleiche die Summen bitte.";
    }

    private static (Dictionary<Umsatz, int> Zeichen, int Falsch) Nachrechnen(List<Umsatz> umsaetze, bool neuesteZuerst)
    {
        var zeichen = new Dictionary<Umsatz, int>();
        var falsch = 0;
        for (var i = 1; i < umsaetze.Count; i++)
        {
            var (frueher, spaeter) = neuesteZuerst ? (umsaetze[i], umsaetze[i - 1]) : (umsaetze[i - 1], umsaetze[i]);
            if (frueher.Abschnitt != spaeter.Abschnitt || spaeter.Saldo is not { } s || frueher.Saldo is not { } f) continue;
            if (Math.Abs(s - f) == spaeter.Betrag.Zahl) zeichen[spaeter] = s < f ? -1 : 1;
            else falsch++;
        }
        return (zeichen, falsch);
    }

    /// <summary>Der erste Umsatz hat keinen Vorgänger, aber der Anfangsstand steht meist irgendwo auf dem Auszug.</summary>
    private static int? AusAnfangsstand(Umsatz u, HashSet<decimal> uebrige) =>
        u.Saldo is not { } s ? null : (uebrige.Contains(s - u.Betrag.Zahl), uebrige.Contains(s + u.Betrag.Zahl)) switch { (true, false) => 1, (false, true) => -1, _ => null };

    private static double Abstand(double links, double rechts, double l, double r) => Math.Min(Math.Abs(links - l), Math.Abs(rechts - r));

    private static (Wort, Wort)? Kopf(List<Wort> worte)
    {
        Wort? finde(string[] namen)
        {
            for (var laenge = 2; laenge > 0; laenge--)
                for (var i = 0; i + laenge <= worte.Count; i++)
                    if (namen.Contains(string.Join(' ', worte.Skip(i).Take(laenge).Select(w => w.Text)).ToLowerInvariant())) return new("", worte[i].Links, worte[i + laenge - 1].Rechts);
            return null;
        }
        return finde(["money out", "paid out", "geld raus", "ausgehend", "ausgang", "ausgänge", "geldausgang", "abgang", "belastung", "belastungen", "soll", "ausgaben", "debit"]) is { } aus
            && finde(["money in", "paid in", "geld rein", "eingehend", "eingang", "eingänge", "geldeingang", "zugang", "gutschrift", "gutschriften", "haben", "einnahmen", "credit"]) is { } ein ? (aus, ein) : null;
    }

    /// <summary>Beträge am Zeilenende. Liefert auch, wie viele Wörter davor stehen.</summary>
    private static (List<Wert> Werte, int Davor) Endbetraege(List<Wort> worte)
    {
        var werte = new List<Wert>();
        var i = worte.Count;
        while (i > 0)
        {
            // Währung und Vorzeichen stehen mal am Betrag, mal als eigenes Wort davor oder dahinter.
            var (ende, j) = (i, i - 1);
            while (j > 0 && ende - j <= 2 && Beiwerk().IsMatch(worte[j].Text)) j--;
            if (!Zahl().IsMatch(worte[j].Text)) break;
            var anfang = j;
            while (anfang > 0 && j - anfang < 2 && Davorstehend().IsMatch(worte[anfang - 1].Text) && worte[anfang].Links - worte[anfang - 1].Rechts < Nah) anfang--;
            if (AlsWert(string.Concat(worte.Skip(anfang).Take(ende - anfang).Select(w => w.Text))) is not { } wert) break;
            werte.Insert(0, wert with { Links = worte[anfang].Links, Rechts = worte[ende - 1].Rechts });
            i = anfang;
        }
        return (werte, i);
    }

    private static Wert? AlsWert(string text)
    {
        var t = text.Replace('\u2212', '-').Replace('\u2013', '-');
        if (Betragsform().Match(t) is not { Success: true } m) return null;
        var ziffern = new string([.. m.Groups["zahl"].Value.Where(char.IsAsciiDigit)]);
        if (ziffern.Length > 12) return null;
        var rest = t.Remove(m.Groups["zahl"].Index, m.Groups["zahl"].Length);
        int? zeichen = rest.Contains('-') || rest.EndsWith('S') ? -1 : rest.Contains('+') || rest.EndsWith('H') ? 1 : null;
        var waehrung = rest.Trim('-', '+', 'S', 'H') switch { "" or "€" or "EUR" => "EUR", "$" => "USD", "£" => "GBP", var w => w };
        return new(decimal.Parse(ziffern, CultureInfo.InvariantCulture) / 100, zeichen, waehrung, 0, 0);
    }

    private static readonly string[][] Monate = [["jan"], ["feb"], ["mär", "mar", "mrz"], ["apr"], ["mai", "may"], ["jun"], ["jul"], ["aug"], ["sep"], ["okt", "oct"], ["nov"], ["dez", "dec"]];

    /// <summary>Liefert, aus wie vielen Wörtern das Datum am Anfang besteht, oder 0.</summary>
    private static int Datum(List<Wort> worte, out DateOnly tag)
    {
        tag = default;
        if (worte.Count == 0) return 0;
        if (DateOnly.TryParseExact(worte[0].Text, ["d.M.yyyy", "d.M.yy", "yyyy-M-d", "d/M/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out tag)) return 1;
        if (worte.Count < 3) return 0;
        // „15. März 2026“, „15 Mar 2026“ oder „Mar 15, 2026“.
        var (erstes, zweites) = (worte[0].Text.TrimEnd('.', ','), worte[1].Text.TrimEnd('.', ','));
        if (!int.TryParse(erstes, NumberStyles.None, CultureInfo.InvariantCulture, out var t)) (erstes, zweites) = (zweites, erstes);
        if (!int.TryParse(erstes, NumberStyles.None, CultureInfo.InvariantCulture, out t) || !int.TryParse(worte[2].Text.TrimEnd(','), NumberStyles.None, CultureInfo.InvariantCulture, out var jahr)) return 0;
        var monat = zweites.All(char.IsLetter) ? Array.FindIndex(Monate, m => m.Any(n => zweites.StartsWith(n, StringComparison.OrdinalIgnoreCase))) + 1 : 0;
        if (monat == 0 || jahr is < 2000 or > 2100 || t < 1 || t > DateTime.DaysInMonth(jahr, monat)) return 0;
        tag = new(jahr, monat, t);
        return 3;
    }

    private const string Geld = @"[€$£]|EUR|USD|GBP|CHF|PLN|SEK|NOK|DKK|CZK|HUF|RON|JPY|CAD|AUD";
    private const string Ziffern = @"(?:\d{1,3}(?:[.,']\d{3})+|\d+)[.,]\d{2}";

    [GeneratedRegex($@"^[-+]?(?:{Geld})?[-+]?(?<zahl>{Ziffern})(?:{Geld})?[-+]?(?:{Geld})?[SH]?$")] private static partial Regex Betragsform();
    [GeneratedRegex($@"^[-+\u2212\u2013]?(?:{Geld})?[-+\u2212\u2013]?{Ziffern}(?:{Geld})?[-+\u2212\u2013SH]?$")] private static partial Regex Zahl();
    [GeneratedRegex($@"^(?:{Geld}|[-+\u2212\u2013SH])$")] private static partial Regex Beiwerk();
    [GeneratedRegex($@"^(?:[-+\u2212\u2013]?(?:{Geld})|[-+\u2212\u2013])$")] private static partial Regex Davorstehend();
    [GeneratedRegex(@"^(?:(?:alter|neuer|anfangs|end|schluss)?\s*-?(?:konto)?(?:saldo|stand)\b|(?:opening|closing) balance\b|übertrag\b)", RegexOptions.IgnoreCase)] private static partial Regex Saldozeile();
    [GeneratedRegex(@"^(?:reverted|pending|declined|ausstehend|rückgängig|storniert|abgelehnt|vorgemerkt)", RegexOptions.IgnoreCase)] private static partial Regex Offen();
    [GeneratedRegex(@"^(?:(?:account|deposit|savings|pockets?|personal|joint) transactions|transactions from|kontotransaktionen|kontoumsätze|transaktionen (?:vom|von)|(?:einlagen|spar\w*)transaktionen)", RegexOptions.IgnoreCase)] private static partial Regex Gebucht();
}
