using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using OwnLedger.Application;

namespace OwnLedger.Infrastructure.Bank;

/// <summary>Liest die Zellen einer Excel-Datei (XLSX) als Text. Formeln werden nicht berechnet, es zählt der gespeicherte Wert.</summary>
internal static class Xlsx
{
    private const int HoechstgroesseTeil = 100_000_000;
    private const int HoechstzahlSpalten = 200;

    /// <summary>Alle Tabellenblätter der Reihe nach, oder null, wenn es keine XLSX-Datei ist.</summary>
    public static List<List<List<string>>>? Lesen(byte[] datei)
    {
        if (!datei.AsSpan().StartsWith("PK\u0003\u0004"u8)) return null;
        try
        {
            using var zip = new ZipArchive(new MemoryStream(datei), ZipArchiveMode.Read);
            if (zip.GetEntry("xl/workbook.xml") is null) return null;
            var mappe = Teil(zip, "xl/workbook.xml")!;
            var ab1904 = Kinder(mappe, "workbookPr").Any(p => p.Attribute("date1904")?.Value is "1" or "true");
            var texte = Teil(zip, "xl/sharedStrings.xml") is { } t ? Kinder(t, "si").Select(Text).ToList() : [];
            var datumsstile = Datumsstile(Teil(zip, "xl/styles.xml"));
            var ziele = Teil(zip, "xl/_rels/workbook.xml.rels")?.Elements().GroupBy(r => r.Attribute("Id")?.Value ?? "").ToDictionary(g => g.Key, g => g.First().Attribute("Target")?.Value ?? "") ?? [];
            var blaetter = new List<List<List<string>>>();
            foreach (var blatt in mappe.Descendants().Where(e => e.Name.LocalName == "sheet"))
            {
                var kennung = blatt.Attributes().FirstOrDefault(a => a.Name.LocalName == "id" && a.Name.NamespaceName.Length > 0)?.Value ?? "";
                if (!ziele.TryGetValue(kennung, out var ziel)) continue;
                if (Teil(zip, ziel.StartsWith('/') ? ziel[1..] : "xl/" + ziel) is { } inhalt) blaetter.Add([.. inhalt.Descendants().Where(e => e.Name.LocalName == "row").Select(z => Zeile(z, texte, datumsstile, ab1904))]);
            }
            return blaetter;
        }
        catch (Exception e) when (e is InvalidDataException or XmlException or FormatException or OverflowException) { throw new FachlicherFehler("Die Excel-Datei ist beschädigt.", e); }
    }

    private static List<string> Zeile(XElement zeile, List<string> texte, HashSet<int> datumsstile, bool ab1904)
    {
        var felder = new List<string>();
        foreach (var zelle in Kinder(zeile, "c"))
        {
            // Leere Zellen fehlen in der Datei. Die Adresse wie „C7“ sagt, wohin eine gehört.
            var spalte = Spalte(zelle.Attribute("r")?.Value) ?? felder.Count;
            if (spalte >= HoechstzahlSpalten) break;
            while (felder.Count <= spalte) felder.Add("");
            felder[spalte] = Wert(zelle, texte, datumsstile, ab1904).Trim();
        }
        return felder;
    }

    private static string Wert(XElement zelle, List<string> texte, HashSet<int> datumsstile, bool ab1904)
    {
        if (Kinder(zelle, "is").FirstOrDefault() is { } direkt) return Text(direkt);
        var roh = Kinder(zelle, "v").FirstOrDefault()?.Value ?? "";
        switch (zelle.Attribute("t")?.Value)
        {
            case "s": return int.TryParse(roh, NumberStyles.None, CultureInfo.InvariantCulture, out var nr) && nr < texte.Count ? texte[nr] : "";
            case "str" or "d" or "b": return roh;
            case "e": return "";
        }
        if (!double.TryParse(roh, NumberStyles.Float, CultureInfo.InvariantCulture, out var zahl)) return roh;
        if (int.TryParse(zelle.Attribute("s")?.Value, out var stil) && datumsstile.Contains(stil) && zahl is > 0 and < 2_900_000)
            return DateTime.FromOADate(zahl + (ab1904 ? 1462 : 0)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        // Excel speichert 98,5 manchmal als 98.499999999999996.
        return Math.Abs(zahl) < 1e15 ? Math.Round((decimal)zahl, 8).ToString(zahl == Math.Floor(zahl) ? "0" : "0.00######", CultureInfo.InvariantCulture) : roh;
    }

    private static HashSet<int> Datumsstile(XElement? stile)
    {
        if (stile is null) return [];
        var eigene = stile.Descendants().Where(e => e.Name.LocalName == "numFmt" && e.Parent!.Name.LocalName == "numFmts").Where(e => IstDatum(e.Attribute("formatCode")?.Value ?? "")).Select(e => e.Attribute("numFmtId")?.Value).ToHashSet();
        return [.. Kinder(stile, "cellXfs").SelectMany(x => Kinder(x, "xf")).Select((x, nr) => (Nr: nr, Format: x.Attribute("numFmtId")?.Value))
            .Where(x => eigene.Contains(x.Format) || (int.TryParse(x.Format, out var f) && f is (>= 14 and <= 17) or 22)).Select(x => x.Nr)];
    }

    /// <summary>Formate mit Jahr oder Tag. Text in Anführungszeichen und Zusätze in Klammern zählen nicht.</summary>
    private static bool IstDatum(string format)
    {
        var (zitat, klammer) = (false, false);
        foreach (var c in format)
        {
            if (c == '"') zitat = !zitat;
            else if (c == '[') klammer = true;
            else if (c == ']') klammer = false;
            else if (!zitat && !klammer && c is 'y' or 'Y' or 'd' or 'D' && !zitat && !klammer) return true;
        }
        return false;
    }

    private static int? Spalte(string? adresse)
    {
        var spalte = 0;
        foreach (var c in (adresse ?? "").TakeWhile(char.IsAsciiLetterUpper).Take(4)) spalte = spalte * 26 + c - 'A' + 1;
        return spalte == 0 ? null : spalte - 1;
    }

    /// <summary>Formatierter Text besteht aus mehreren Stücken. Aussprachehilfen (rPh) gehören nicht dazu.</summary>
    private static string Text(XElement e) => string.Concat(e.Descendants().Where(t => t.Name.LocalName == "t" && t.Parent!.Name.LocalName != "rPh").Select(t => t.Value));

    private static IEnumerable<XElement> Kinder(XElement e, string name) => e.Elements().Where(k => k.Name.LocalName == name);

    private static XElement? Teil(ZipArchive zip, string pfad)
    {
        if (zip.GetEntry(pfad) is not { } eintrag) return null;
        using var strom = eintrag.Open();
        // Die Zeichengrenze schützt auch vor absichtlich stark gepackten Dateien.
        using var leser = XmlReader.Create(strom, new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = HoechstgroesseTeil });
        return XDocument.Load(leser).Root;
    }
}
