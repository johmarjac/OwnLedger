using System.Globalization;
using System.IO.Compression;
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
            pruefsummen.sha256     Prüfsummen aller Dateien, prüfbar mit „sha256sum -c“.

            Spalten, die auf _cent enden, sind Beträge in ganzen Cent. Spalten, die auf _id enden, verweisen auf die Spalte id der genannten Tabelle.
            In buchung steht jede Zahlung, in position ihre Aufteilung auf Kategorien und Steuer. protokoll enthält alle Änderungen in der Reihenfolge, in der sie entstanden sind.

            Beginnt ein Text in den CSV-Dateien mit =, +, - oder @, steht ein Apostroph davor, damit Tabellenprogramme ihn nicht als Formel ausführen. In alles.json steht das Original.

            Diese Dateien sind NICHT verschlüsselt.
            """));

        var tabellen = datenbank.Lesen(a => a.Liste("SELECT name FROM sqlite_schema WHERE type='table' AND name NOT LIKE 'sqlite_%' ORDER BY name", r => r.GetString(0))
            .Select(name =>
            {
                string[] spalten = [.. a.Liste($"SELECT name FROM pragma_table_info('{name}') ORDER BY cid", r => r.GetString(0))];
                return (name, spalten, zeilen: a.Liste($"SELECT * FROM \"{name}\"", r => Enumerable.Range(0, r.FieldCount).Select(i => r.GetValue(i) switch { DBNull => null, byte[] b => Convert.ToHexStringLower(b), var w => w }).ToArray()));
            }).ToList());

        using (var speicher = new MemoryStream())
        {
            using (var json = new Utf8JsonWriter(speicher, new() { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            {
                json.WriteStartObject();
                foreach (var t in tabellen)
                {
                    json.WriteStartArray(t.name);
                    foreach (var zeile in t.zeilen)
                    {
                        json.WriteStartObject();
                        for (var i = 0; i < zeile.Length; i++)
                        {
                            json.WritePropertyName(t.spalten[i]);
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
        foreach (var t in tabellen) ablegen($"daten/{t.name}.csv", Csv([t.spalten, .. t.zeilen]));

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
