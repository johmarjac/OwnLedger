using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using OwnLedger.Application;
using OwnLedger.Application.Bank;

namespace OwnLedger.Infrastructure.Bank;

/// <summary>Liest Kontoauszüge im Format CAMT.053 und CAMT.052, einzeln oder als ZIP. Das Ergebnis ist eine Tabelle, damit danach alles wie bei CSV läuft.</summary>
internal static class Camt
{
    private const long Hoechstgroesse = 100_000_000;
    private static readonly string[] Spalten = ["Buchungstag", "Name", "IBAN", "Verwendungszweck", "Betrag"];

    /// <summary>Liefert null, wenn die Datei weder XML noch ZIP ist.</summary>
    public static CsvTabelle? Lesen(byte[] datei)
    {
        if (datei.AsSpan().StartsWith("PK\u0003\u0004"u8)) return new(Spalten, [.. Zip(datei).SelectMany(Auszug)]);
        var anfang = datei.AsSpan(datei.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? 3 : 0).TrimStart(" \t\r\n"u8);
        return anfang.StartsWith("<"u8) ? new(Spalten, Auszug(datei)) : null;
    }

    private static List<byte[]> Zip(byte[] datei)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(datei), ZipArchiveMode.Read);
            var dateien = new List<byte[]>();
            var rest = Hoechstgroesse;
            foreach (var e in zip.Entries.Where(e => e.Name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).OrderBy(e => e.FullName, StringComparer.Ordinal))
            {
                // Die Größenangabe im ZIP kann falsch sein, deshalb zählt nur, was wirklich herauskommt.
                using var strom = e.Open();
                using var ziel = new MemoryStream();
                var puffer = new byte[81920];
                for (int n; (n = strom.Read(puffer)) > 0;)
                {
                    if ((rest -= n) < 0) throw new FachlicherFehler("Das ZIP-Archiv ist zu groß.");
                    ziel.Write(puffer, 0, n);
                }
                dateien.Add(ziel.ToArray());
            }
            return dateien.Count > 0 ? dateien : throw new FachlicherFehler("In diesem ZIP-Archiv liegen keine Kontoauszüge im Format CAMT.");
        }
        catch (InvalidDataException) { throw new FachlicherFehler("Das ZIP-Archiv ist beschädigt."); }
    }

    private static List<IReadOnlyList<string>> Auszug(byte[] datei)
    {
        XElement wurzel;
        try
        {
            using var leser = XmlReader.Create(new MemoryStream(datei), new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = Hoechstgroesse });
            wurzel = XDocument.Load(leser).Root!;
        }
        catch (XmlException) { throw new FachlicherFehler("Diese XML-Datei ist beschädigt oder kein Kontoauszug."); }
        if (!wurzel.Descendants().Any(e => e.Name.LocalName is "Stmt" or "Rpt")) throw new FachlicherFehler("Diese XML-Datei ist kein Kontoauszug im Format CAMT.053 oder CAMT.052.");
        return [.. wurzel.Descendants().Where(e => e.Name.LocalName == "Ntry" && e.Parent!.Name.LocalName is "Stmt" or "Rpt").SelectMany(Umsatz)];
    }

    private static IEnumerable<IReadOnlyList<string>> Umsatz(XElement ntry)
    {
        // Vorgemerkte Umsätze können sich noch ändern und kommen später gebucht wieder.
        if (Text(ntry, "Sts") is "PDNG" or "INFO" || Text(ntry, "Sts", "Cd") is "PDNG" or "INFO") return [];
        var tag = Tag(ntry, "BookgDt") ?? Tag(ntry, "ValDt") ?? throw new FachlicherFehler("Ein Umsatz im Kontoauszug hat kein Datum.");
        var gesamt = Betrag(Kind(ntry, "Amt"));
        var einzeln = ntry.Elements().Where(e => e.Name.LocalName == "NtryDtls").SelectMany(e => e.Elements()).Where(e => e.Name.LocalName == "TxDtls").ToList();
        // Sammelbuchungen nur aufteilen, wenn die Teile zusammen den Umsatz ergeben.
        var betraege = einzeln.Select(t => Kind(t, "Amt") ?? Kind(t, "AmtDtls", "TxAmt", "Amt")).ToList();
        if (einzeln.Count > 1 && betraege.All(b => b is not null && Waehrung(b) == "EUR"))
        {
            var werte = einzeln.Zip(betraege, (t, b) => Vorzeichen(Text(t, "CdtDbtInd") is { Length: > 0 } r ? r : Text(ntry, "CdtDbtInd")) * Betrag(b)).ToList();
            if (werte.Sum() == Vorzeichen(Text(ntry, "CdtDbtInd")) * gesamt) return einzeln.Zip(werte, (t, w) => Zeile(ntry, t, tag, w));
        }
        return [Zeile(ntry, einzeln.Count == 1 ? einzeln[0] : null, tag, Vorzeichen(Text(ntry, "CdtDbtInd")) * gesamt)];
    }

    private static IReadOnlyList<string> Zeile(XElement ntry, XElement? tx, string tag, decimal betrag)
    {
        // Bei einer Rückbuchung stehen die Beteiligten noch so wie bei der ursprünglichen Zahlung.
        var eingang = betrag > 0 != (Text(ntry, "RvslInd") is "true" or "1");
        var rolle = eingang ? "Dbtr" : "Cdtr";
        var beteiligte = Kind(tx, "RltdPties");
        string[] namen = [Text(beteiligte, rolle, "Nm"), Text(beteiligte, rolle, "Pty", "Nm"), Text(beteiligte, "Ultmt" + rolle, "Nm"), Text(beteiligte, "Ultmt" + rolle, "Pty", "Nm")];
        var frei = Kind(tx, "RmtInf")?.Elements().Where(e => e.Name.LocalName == "Ustrd").Select(e => e.Value.Trim()) ?? [];
        var strukturiert = Text(tx, "RmtInf", "Strd", "CdrInf", "Ref") is { Length: > 0 } ref1 ? ref1 : Text(tx, "RmtInf", "Strd", "CdtrRefInf", "Ref");
        var zweck = string.Concat(frei) is { Length: > 0 } text ? text : strukturiert.Length > 0 ? strukturiert : Text(tx, "AddtlTxInf") is { Length: > 0 } zusatz ? zusatz : Text(ntry, "AddtlNtryInf");
        return [tag, namen.FirstOrDefault(n => n.Length > 0) ?? "", Text(beteiligte, rolle + "Acct", "Id", "IBAN"), zweck, betrag.ToString("0.00", CultureInfo.GetCultureInfo("de-DE"))];
    }

    private static int Vorzeichen(string richtung) => richtung switch
    {
        "CRDT" => 1,
        "DBIT" => -1,
        _ => throw new FachlicherFehler("Bei einem Umsatz im Kontoauszug fehlt, ob er ein- oder ausgeht."),
    };

    private static string? Waehrung(XElement? betrag) => betrag?.Attribute("Ccy")?.Value;

    private static decimal Betrag(XElement? e)
    {
        if (Waehrung(e) != "EUR") throw new FachlicherFehler("Der Kontoauszug enthält Umsätze in einer fremden Währung. Gebucht wird nur in Euro.");
        return decimal.TryParse(e!.Value, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out var b) && b < 1_000_000_000m && decimal.Round(b, 2) == b
            ? b : throw new FachlicherFehler($"Der Betrag „{e.Value}“ im Kontoauszug ist nicht lesbar.");
    }

    private static string? Tag(XElement ntry, string name) =>
        (Text(ntry, name, "Dt") is { Length: > 0 } tag ? tag : Text(ntry, name, "DtTm")) is { Length: >= 10 } t ? t[..10] : null;

    private static XElement? Kind(XElement? e, params string[] pfad)
    {
        foreach (var name in pfad) e = e?.Elements().FirstOrDefault(k => k.Name.LocalName == name);
        return e;
    }

    private static string Text(XElement? e, params string[] pfad) => Kind(e, pfad) is { HasElements: false } k ? k.Value.Trim() : "";
}
