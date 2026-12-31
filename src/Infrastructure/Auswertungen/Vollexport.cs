using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using OwnLedger.Application.Auswertungen;
using OwnLedger.Application.Buchen;
using OwnLedger.Application.Stammdaten;
using OwnLedger.Domain;
using OwnLedger.Domain.Steuern;
using OwnLedger.Infrastructure.Daten;

namespace OwnLedger.Infrastructure.Auswertungen;

/// <summary>Alles, was im Buch steht, in Formaten, die jedes andere Programm lesen kann. Neue Tabellen kommen von allein mit.</summary>
public sealed class Vollexport(Datenbank datenbank, IBelege belege, IStammdaten stammdaten, IAuswertungen auswertungen, IAnlagen anlagen, TimeProvider uhr) : IVollexport
{
    private static readonly CultureInfo Deutsch = CultureInfo.GetCultureInfo("de-DE");

    public void Schreiben(Stream ziel)
    {
        var summen = new StringBuilder();
        using var zip = new ZipArchive(ziel, ZipArchiveMode.Create, leaveOpen: true);

        void ablegen(string name, byte[] inhalt, bool packen = true)
        {
            using (var s = zip.CreateEntry(name, packen ? CompressionLevel.Optimal : CompressionLevel.NoCompression).Open()) s.Write(inhalt);
            summen.Append(Convert.ToHexStringLower(SHA256.HashData(inhalt))).Append("  ").Append(name).Append('\n');
        }

        ablegen("LIESMICH.txt", Text($"""
            Vollexport aus OwnLedger, {uhr.GetLocalNow():dd.MM.yyyy HH:mm} Uhr
            Unternehmen: {stammdaten.Unternehmen().Name}

            daten/*.csv            Alle Tabellen. UTF-8, Trennzeichen Semikolon, Tage als JJJJ-MM-TT.
            daten/alles.json       Dieselben Tabellen in einer Datei.
            belege/                Alle Belege als unveränderte Originale. Der Dateiname beginnt mit der Kennung aus beleg.csv.
            auswertungen/          EÜR, Umsatzsteuer und Anlagenverzeichnis je Jahr.
            index.xml              Beschreibung der Tabellen für Prüfprogramme der Finanzverwaltung, dazu gehört gdpdu-01-09-2004.dtd.
            pruefsummen.sha256     Prüfsummen aller Dateien, prüfbar mit „sha256sum -c“.

            Spalten, die auf _cent enden, sind Beträge in ganzen Cent. Spalten, die auf _id enden, verweisen auf die Spalte id der genannten Tabelle.
            In buchung steht jede Zahlung, in position ihre Aufteilung auf Kategorien und Steuer. protokoll enthält alle Änderungen in der Reihenfolge, in der sie entstanden sind.

            Beginnt ein Text in den CSV-Dateien mit =, +, - oder @, steht ein Apostroph davor, damit Tabellenprogramme ihn nicht als Formel ausführen. Zeilenumbrüche innerhalb eines Textes sind dort durch Leerzeichen ersetzt. In alles.json steht das Original.

            Diese Dateien sind NICHT verschlüsselt.
            """));

        var tabellen = datenbank.Lesen(a => a.Liste("SELECT name FROM sqlite_schema WHERE type='table' AND name NOT LIKE 'sqlite_%' ORDER BY name", r => r.GetString(0))
            .Select(name =>
            {
                var spalten = a.Liste($"SELECT name, type, pk FROM pragma_table_info('{name}') ORDER BY cid", r => (Name: r.GetString(0), Typ: r.GetString(1), Schluessel: r.GetInt32(2)));
                return new Exporttabelle(name, [.. spalten.Select(s => s.Name)], [.. spalten.Select(s => s.Typ)], [.. spalten.Where(s => s.Schluessel > 0).OrderBy(s => s.Schluessel).Select(s => s.Name)],
                    a.Liste($"SELECT \"from\", \"table\" FROM pragma_foreign_key_list('{name}') ORDER BY id", r => (r.GetString(0), r.GetString(1))),
                    [.. a.Liste($"SELECT * FROM \"{name}\"", r => Enumerable.Range(0, r.FieldCount).Select(i => r.GetValue(i) switch { DBNull => null, byte[] b => Convert.ToHexStringLower(b), var w => w }).ToArray())]);
            }).ToList());

        using (var speicher = new MemoryStream())
        {
            using (var json = new Utf8JsonWriter(speicher, new() { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            {
                json.WriteStartObject();
                foreach (var t in tabellen)
                {
                    json.WriteStartArray(t.Name);
                    foreach (var zeile in t.Zeilen)
                    {
                        json.WriteStartObject();
                        for (var i = 0; i < zeile.Length; i++)
                        {
                            json.WritePropertyName(t.Spalten[i]);
                            JsonSerializer.Serialize(json, zeile[i]);
                        }
                        json.WriteEndObject();
                    }
                    json.WriteEndArray();
                }
                json.WriteEndObject();
            }
            ablegen("daten/alles.json", speicher.ToArray());
        }
        // Prüfprogramme lesen zeilenweise und kämen mit Umbrüchen innerhalb eines Feldes durcheinander.
        foreach (var t in tabellen) ablegen($"daten/{t.Name}.csv", Csv([t.Spalten, .. t.Zeilen.Select(z => z.Select(w => w is string x ? x.ReplaceLineEndings(" ") : w).ToArray())]));
        ablegen("index.xml", Prueferindex.Schreiben(tabellen, stammdaten.Unternehmen(), uhr.GetLocalNow().ToString("dd.MM.yyyy HH:mm", Deutsch)));
        ablegen(Prueferindex.Dtd, Vorlage(Prueferindex.Dtd));

        foreach (var jahr in auswertungen.Jahre())
        {
            ablegen($"auswertungen/{jahr}-EUER.csv", EurCsv(auswertungen.Eur(jahr)));
            ablegen($"auswertungen/{jahr}-Anlagen.csv", anlagen.AlsCsv(jahr));
            ablegen($"auswertungen/{jahr}-Umsatzsteuer.csv", UmsatzsteuerCsv(auswertungen.Umsatzsteuer(new(jahr, Voranmeldung.Keine, 0))));
        }
        foreach (var b in belege.Suchen()) ablegen($"belege/{b.Id:N} {Dateiname(b)}", belege.Inhalt(b), packen: false);

        using var ende = zip.CreateEntry("pruefsummen.sha256").Open();
        ende.Write(new UTF8Encoding(false).GetBytes(summen.ToString()));
    }

    public byte[] Verfahrensdokumentation()
    {
        var u = stammdaten.Unternehmen();
        var status = Steuerstatus.Am(stammdaten.Steuerstatus(), DateOnly.FromDateTime(uhr.GetLocalNow().DateTime));
        string oder(string wert, string sonst) => WebUtility.HtmlEncode(wert.Trim().Length > 0 ? wert.Trim() : $"[{sonst} ergänzen]");
        return Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(Vorlage("Verfahrensdokumentation.html"))
            .Replace("{{Name}}", oder(u.Name, "Name"))
            .Replace("{{Inhaber}}", oder(u.Inhaber, "Inhaber"))
            .Replace("{{Anschrift}}", oder(u.Strasse.Length > 0 ? $"{u.Strasse}, {u.Plz} {u.Ort}" : "", "Anschrift"))
            .Replace("{{Steuernummer}}", oder(u.Steuernummer.Length > 0 ? u.Steuernummer : u.UstId, "Steuernummer"))
            .Replace("{{Besteuerung}}", status switch { null => "[Besteuerung ergänzen]", { Besteuerung: Besteuerung.Kleinunternehmer } => "Kleinunternehmer nach § 19 UStG", { Versteuerung: Versteuerungsart.Ist } => "Regelbesteuerung nach vereinnahmten Entgelten (§ 20 UStG)", _ => "Regelbesteuerung nach vereinbarten Entgelten (§ 16 UStG)" })
            .Replace("{{Geldkonten}}", oder(string.Join(", ", stammdaten.Geldkonten().Where(k => k.Aktiv).Select(k => k.Name)), "Geldkonten"))
            .Replace("{{Stand}}", uhr.GetLocalNow().ToString("dd.MM.yyyy", Deutsch)));
    }

    private static byte[] Vorlage(string name)
    {
        using var quelle = typeof(Vollexport).Assembly.GetManifestResourceStream(name)!;
        using var ziel = new MemoryStream();
        quelle.CopyTo(ziel);
        return ziel.ToArray();
    }

    internal static byte[] EurCsv(Eur e) => Csv(
    [
        ["Gruppe", "Zeile", "Betrag", "Davon nicht abziehbar", "Anlage EÜR"],
        .. e.Zeilen.Select(z => new object?[] { z.Feld.Gruppe switch { EurGruppe.Einnahmen => "Einnahmen", EurGruppe.Ausgaben => "Ausgaben", _ => "Beschränkt abziehbar" }, z.Feld.Name, Euro(z.Betrag), Euro(z.NichtAbziehbar), z.Feld.Stelle(e.Jahr) }),
        ["", "Summe Einnahmen", Euro(e.Einnahmen), "", ""], ["", "Summe Ausgaben", Euro(e.Ausgaben), "", ""], ["", "Gewinn", Euro(e.Gewinn), "", ""],
    ]);

    internal static byte[] AnlagenCsv(IReadOnlyList<Anlagenzeile> zeilen) => Csv(
    [
        ["Anlage", "Angeschafft", "Abgang", "Anschaffungskosten", "Methode", "Nutzungsdauer in Jahren", "Buchwert Anfang", "Zugang", "Abschreibung", "Restbuchwert Abgang", "Buchwert Ende"],
        .. zeilen.Select(z => new object?[] { z.Anlage.Name, z.Anlage.AngeschafftAm.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), z.Anlage.AbgangAm?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Euro(z.Anlage.Kosten), z.Anlage.Methode.ToString(), z.Anlage.Jahre, Euro(z.Anfang), Euro(z.Zugang), Euro(z.Abschreibung), Euro(z.Abgang), Euro(z.Ende) }),
    ]);

    internal static byte[] UmsatzsteuerCsv(Umsatzsteuer u) => Csv(
    [
        ["Feld", "Bemessungsgrundlage", "Steuer", "Voranmeldung"],
        .. u.Zeilen.Select(z => new object?[] { z.Feld.Name(), z.Grundlage is { } g ? Euro(g) : "", z.Steuer is { } s ? Euro(s) : "", z.Feld.Stelle(u.Zeitraum) }),
        ["Zahllast", "", Euro(u.Zahllast), Formulare.Zahllast(u.Zeitraum)],
    ]);

    internal static byte[] MeldungCsv(ZusammenfassendeMeldung m) => Csv(
    [
        ["Länderkennzeichen", "USt-IdNr.", "Betrag in Euro", "Art der Leistung", "Kunde"],
        .. m.Zeilen.Select(z => new object?[] { z.UstId.Length > 2 ? z.UstId[..2] : "", z.UstId.Length > 2 ? z.UstId[2..] : "", z.Betrag.Euro.ToString("0", Deutsch), z.Leistung ? "S" : "L", z.Name }),
    ]);

    private static string Euro(Geldbetrag b) => b.Euro.ToString("0.00", Deutsch);

    private static string Dateiname(Beleg b)
    {
        var name = new string([.. b.Name.Select(c => char.IsControl(c) || "\\/:*?\"<>|".Contains(c) ? '_' : c)]).Trim(' ', '.');
        name = name.Length > 100 ? name[..100] : name;
        var endung = b.Typ switch { "application/pdf" => ".pdf", "application/xml" => ".xml", "image/png" => ".png", "image/webp" => ".webp", _ => ".jpg" };
        return Path.GetExtension(name).Length > 0 ? name : name + endung;
    }

    private static byte[] Text(string text) => [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(text.ReplaceLineEndings("\r\n"))];

    private static byte[] Csv(IEnumerable<object?[]> zeilen) => Text(string.Join('\n', zeilen.Select(z => string.Join(';', z.Select(Feld)))) + "\n");

    private static string Feld(object? wert)
    {
        var t = Convert.ToString(wert, CultureInfo.InvariantCulture) ?? "";
        // Tabellenprogramme würden Text am Zeilenanfang mit = + - @ als Formel ausführen.
        if (wert is string && t.Length > 0 && t[0] is '=' or '+' or '@' || (wert is string && t.StartsWith('-') && !decimal.TryParse(t, NumberStyles.Number, Deutsch, out _))) t = "'" + t;
        return t.AsSpan().IndexOfAny(";\"\r\n") >= 0 ? "\"" + t.Replace("\"", "\"\"") + "\"" : t;
    }
}
