using System.Globalization;
using System.Text;
using OwnLedger.Application;
using OwnLedger.Application.Auswertungen;
using OwnLedger.Application.Buchen;
using OwnLedger.Application.Stammdaten;
using OwnLedger.Domain.Steuern;
using OwnLedger.Infrastructure.Daten;

namespace OwnLedger.Infrastructure.Auswertungen;

/// <summary>Buchungsstapel im DATEV-Format (EXTF 700, Datenkategorie 21, Formatversion 13).</summary>
public sealed class Datev(Datenbank datenbank, IBuchungen buchungen, IStammdaten stammdaten, TimeProvider uhr) : IDatev
{
    private const string Schluessel = "kontenplan";
    private static readonly CultureInfo Deutsch = CultureInfo.GetCultureInfo("de-DE");

    internal static readonly string[] Spalten =
    [
        "Umsatz (ohne Soll/Haben-Kz)", "Soll/Haben-Kennzeichen", "WKZ Umsatz", "Kurs", "Basis-Umsatz", "WKZ Basis-Umsatz", "Konto", "Gegenkonto (ohne BU-Schlüssel)", "BU-Schlüssel", "Belegdatum",
        "Belegfeld 1", "Belegfeld 2", "Skonto", "Buchungstext", "Postensperre", "Diverse Adressnummer", "Geschäftspartnerbank", "Sachverhalt", "Zinssperre", "Beleglink",
        .. Paare("Beleginfo", 8), "KOST1 - Kostenstelle", "KOST2 - Kostenstelle", "Kost-Menge", "EU-Land u. UStID", "EU-Steuersatz", "Abw. Versteuerungsart", "Sachverhalt L+L", "Funktionsergänzung L+L",
        "BU 49 Hauptfunktionstyp", "BU 49 Hauptfunktionsnummer", "BU 49 Funktionsergänzung", .. Paare("Zusatzinformation", 20), "Stück", "Gewicht", "Zahlweise", "Forderungsart", "Veranlagungsjahr",
        "Zugeordnete Fälligkeit", "Skontotyp", "Auftragsnummer", "Buchungstyp", "USt-Schlüssel (Anzahlungen)", "EU-Land (Anzahlungen)", "Sachverhalt L+L (Anzahlungen)", "EU-Steuersatz (Anzahlungen)",
        "Erlöskonto (Anzahlungen)", "Herkunft-Kz", "Buchungs GUID", "KOST-Datum", "SEPA-Mandatsreferenz", "Skontosperre", "Gesellschaftername", "Beteiligtennummer", "Identifikationsnummer", "Zeichnernummer",
        "Postensperre bis", "Bezeichnung SoBil-Sachverhalt", "Kennzeichen SoBil-Buchung", "Festschreibung", "Leistungsdatum", "Datum Zuord. Steuerperiode", "Fälligkeit", "Generalumkehr (GU)", "Steuersatz", "Land",
        "Abrechnungsreferent", "BVV-Position", "EU-Land u. UStID (Ursprung)", "EU-Steuersatz (Ursprung)", "Abw. Skontokonto",
    ];

    public Kontenplan Plan() => datenbank.Lesen(a => a.Einstellung(Schluessel)) is { } json ? Werte.AusJson<Kontenplan>(json) : new();

    public void Speichern(Kontenplan plan)
    {
        if (plan.Pruefen() is [var fehler, ..]) throw new FachlicherFehler(fehler);
        datenbank.Schreiben(a =>
        {
            a.Einstellen(Schluessel, Werte.AlsJson(plan));
            a.Protokollieren("geändert", "einstellung", Schluessel, Werte.AlsJson(plan));
        });
    }

    public Buchungsstapel Berechnen(Steuerzeitraum zeitraum) =>
        Buchungsstapel.Berechnen(zeitraum, Plan(), buchungen.Alle(), stammdaten.Kategorien(), stammdaten.Geldkonten(), stammdaten.Steuerstatus());

    public byte[] Schreiben(Steuerzeitraum zeitraum)
    {
        var stapel = Berechnen(zeitraum);
        if (stapel.OhneKonto.Count > 0) throw new FachlicherFehler($"Trage zuerst ein Konto ein für: {string.Join(", ", stapel.OhneKonto)}.");
        if (stapel.Zeilen.Count == 0) throw new FachlicherFehler("In diesem Zeitraum gibt es keine Zahlungen.");
        var plan = Plan();
        var kontakte = stammdaten.Kontakte().ToDictionary(k => k.Id, k => k.Name);
        static string tag(DateOnly d) => d.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

        var text = new StringBuilder();
        void zeile(IEnumerable<string> felder) => text.AppendJoin(';', felder).Append("\r\n");
        zeile([Text("EXTF", 4), "700", "21", Text("Buchungsstapel", 30), "13", uhr.GetLocalNow().ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture), "", Text("", 2), Text("OwnLedger", 25), Text("", 10),
            plan.Berater.Length > 0 ? plan.Berater : "1001", plan.Mandant.Length > 0 ? plan.Mandant : "1", tag(new(zeitraum.Jahr, 1, 1)), "4", tag(zeitraum.Von), tag(zeitraum.Bis),
            Text(zeitraum.Name, 30), Text("", 2), "1", "0", "0", Text("EUR", 3), "", Text("", 2), "", "", Text(plan.Rahmen == Kontenrahmen.Skr03 ? "03" : "04", 2), "", "", Text("", 1), Text("", 1)]);
        zeile(Spalten);
        foreach (var z in stapel.Zeilen)
        {
            var b = z.Buchung;
            var felder = Enumerable.Repeat("", Spalten.Length).ToArray();
            felder[0] = z.Betrag.Euro.ToString("0.00", Deutsch);
            felder[1] = Text(z.Soll ? "S" : "H", 1);
            felder[2] = Text("EUR", 3);
            (felder[6], felder[7]) = (z.Konto, z.Gegenkonto);
            if (z.Schluessel.Length > 0) felder[8] = Text(z.Schluessel, 4);
            felder[9] = b.Datum!.Value.ToString("ddMM", CultureInfo.InvariantCulture);
            // Andere Zeichen lehnt der Import im Belegfeld ab.
            felder[10] = Text(new([.. b.Belegnummer.Where(c => char.IsAsciiLetterOrDigit(c) || "$&%*+-/".Contains(c))]), 36);
            felder[13] = Text(b.KontaktId is { } k ? $"{kontakte[k]}: {b.Text}" : b.Text, 60);
            felder[113] = "0";
            zeile(felder);
        }
        return CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetBytes(text.ToString());
    }

    private static string Text(string wert, int laenge)
    {
        var t = new string([.. wert.Select(c => char.IsControl(c) ? ' ' : c)]);
        return "\"" + (t.Length > laenge ? t[..laenge] : t).Replace("\"", "\"\"") + "\"";
    }

    private static IEnumerable<string> Paare(string name, int anzahl) => Enumerable.Range(1, anzahl).SelectMany(n => new[] { $"{name} - Art {n}", $"{name} - Inhalt {n}" });
}
