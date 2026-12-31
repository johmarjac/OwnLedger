using System.Globalization;
using System.Security;
using System.Text;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;

namespace OwnLedger.Infrastructure.Rechnungen;

/// <summary>
/// Macht aus einem PDFsharp-Dokument ein PDF/A-3b mit eingebetteter E-Rechnung.
/// PDFsharp selbst kennzeichnet Dokumente nur als PDF/A-1, deshalb wird die Beschreibung (XMP) nach dem Speichern als neuere Fassung angehängt.
/// </summary>
internal static class PdfA3
{
    public static byte[] Speichern(PdfDocument dokument, byte[]? xml, DateTimeOffset zeit)
    {
        var katalog = dokument.Internals.Catalog;
        Farbprofil(dokument, katalog);
        if (xml is not null) Einbetten(dokument, katalog, xml, zeit);
        dokument.Info.CreationDate = dokument.Info.ModificationDate = zeit.LocalDateTime;
        using var ziel = new MemoryStream();
        dokument.Save(ziel, false);
        return MitBeschreibung(ziel.ToArray(), Beschreibung(dokument.Info, xml is not null, zeit));
    }

    private static void Farbprofil(PdfDocument dokument, PdfCatalog katalog)
    {
        var profil = new PdfDictionary(dokument);
        profil.CreateStream(Ressource("sRGB2014.icc"));
        profil.Elements.SetInteger("/N", 3);
        dokument.Internals.AddObject(profil);
        var absicht = new PdfDictionary(dokument);
        absicht.Elements.SetName("/Type", "/OutputIntent");
        absicht.Elements.SetName("/S", "/GTS_PDFA1");
        absicht.Elements.SetString("/OutputConditionIdentifier", "sRGB");
        absicht.Elements.SetString("/Info", "sRGB2014");
        absicht.Elements.SetReference("/DestOutputProfile", profil);
        katalog.Elements["/OutputIntents"] = new PdfArray(dokument, absicht);
    }

    private static void Einbetten(PdfDocument dokument, PdfCatalog katalog, byte[] xml, DateTimeOffset zeit)
    {
        const string name = "factur-x.xml";
        var datei = new PdfDictionary(dokument);
        datei.CreateStream(xml);
        datei.Elements.SetName("/Type", "/EmbeddedFile");
        datei.Elements.SetName("/Subtype", "/text/xml");
        var werte = new PdfDictionary(dokument);
        werte.Elements.SetInteger("/Size", xml.Length);
        werte.Elements.SetDateTime("/ModDate", zeit.LocalDateTime);
        datei.Elements["/Params"] = werte;
        dokument.Internals.AddObject(datei);

        var inhalt = new PdfDictionary(dokument);
        inhalt.Elements.SetReference("/F", datei);
        inhalt.Elements.SetReference("/UF", datei);
        var eintrag = new PdfDictionary(dokument);
        eintrag.Elements.SetName("/Type", "/Filespec");
        eintrag.Elements.SetString("/F", name);
        eintrag.Elements.SetString("/UF", name);
        eintrag.Elements.SetString("/Desc", "E-Rechnung nach EN 16931");
        eintrag.Elements.SetName("/AFRelationship", "/Alternative");
        eintrag.Elements["/EF"] = inhalt;
        dokument.Internals.AddObject(eintrag);

        katalog.Elements["/AF"] = new PdfArray(dokument, eintrag.Reference!);
        var dateien = new PdfDictionary(dokument);
        dateien.Elements["/Names"] = new PdfArray(dokument, new PdfString(name), eintrag.Reference!);
        var namen = new PdfDictionary(dokument);
        namen.Elements["/EmbeddedFiles"] = dateien;
        katalog.Elements["/Names"] = namen;
    }

    /// <summary>Hängt eine neue Fassung des Metadaten-Objekts an, wie es die PDF-Norm für Änderungen vorsieht.</summary>
    private static byte[] MitBeschreibung(byte[] pdf, string xmp)
    {
        var text = Encoding.Latin1.GetString(pdf);
        var nummer = Zahl(text, text.LastIndexOf("/Metadata ", StringComparison.Ordinal) + "/Metadata ".Length);
        var ende = text.LastIndexOf("trailer", StringComparison.Ordinal);
        var alteTabelle = Zahl(text, text.LastIndexOf("startxref", StringComparison.Ordinal) + "startxref".Length);
        var anfang = text.IndexOf("<<", ende, StringComparison.Ordinal);
        var anhang = text[(anfang + 2)..text.LastIndexOf(">>", StringComparison.Ordinal)];

        using var ziel = new MemoryStream();
        void schreiben(string s) => ziel.Write(Encoding.Latin1.GetBytes(s));
        ziel.Write(pdf);
        schreiben("\n");
        var ort = ziel.Position;
        var inhalt = Encoding.UTF8.GetBytes(xmp);
        schreiben($"{nummer} 0 obj\n<</Type/Metadata/Subtype/XML/Length {inhalt.Length}>>\nstream\n");
        ziel.Write(inhalt);
        schreiben("\nendstream\nendobj\n");
        var tabelle = ziel.Position;
        schreiben($"xref\n{nummer} 1\n{ort:0000000000} 00000 n \ntrailer\n<<{anhang}/Prev {alteTabelle}>>\nstartxref\n{tabelle}\n%%EOF\n");
        return ziel.ToArray();
    }

    private static long Zahl(string text, int ab)
    {
        while (char.IsWhiteSpace(text[ab])) ab++;
        var bis = ab;
        while (char.IsAsciiDigit(text[bis])) bis++;
        return long.Parse(text.AsSpan(ab, bis - ab), CultureInfo.InvariantCulture);
    }

    private static string Beschreibung(PdfDocumentInformation info, bool mitXml, DateTimeOffset zeit)
    {
        static string s(string t) => SecurityElement.Escape(t) ?? "";
        var datum = zeit.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);
        var zugferd = !mitXml ? "" : """
            <rdf:Description rdf:about="" xmlns:pdfaExtension="http://www.aiim.org/pdfa/ns/extension/" xmlns:pdfaSchema="http://www.aiim.org/pdfa/ns/schema#" xmlns:pdfaProperty="http://www.aiim.org/pdfa/ns/property#">
              <pdfaExtension:schemas><rdf:Bag><rdf:li rdf:parseType="Resource">
                <pdfaSchema:schema>Factur-X PDFA Extension Schema</pdfaSchema:schema>
                <pdfaSchema:namespaceURI>urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#</pdfaSchema:namespaceURI>
                <pdfaSchema:prefix>fx</pdfaSchema:prefix>
                <pdfaSchema:property><rdf:Seq>
                  <rdf:li rdf:parseType="Resource"><pdfaProperty:name>DocumentFileName</pdfaProperty:name><pdfaProperty:valueType>Text</pdfaProperty:valueType><pdfaProperty:category>external</pdfaProperty:category><pdfaProperty:description>The name of the embedded XML document</pdfaProperty:description></rdf:li>
                  <rdf:li rdf:parseType="Resource"><pdfaProperty:name>DocumentType</pdfaProperty:name><pdfaProperty:valueType>Text</pdfaProperty:valueType><pdfaProperty:category>external</pdfaProperty:category><pdfaProperty:description>The type of the hybrid document in capital letters</pdfaProperty:description></rdf:li>
                  <rdf:li rdf:parseType="Resource"><pdfaProperty:name>Version</pdfaProperty:name><pdfaProperty:valueType>Text</pdfaProperty:valueType><pdfaProperty:category>external</pdfaProperty:category><pdfaProperty:description>The version of the standard applied to the embedded XML document</pdfaProperty:description></rdf:li>
                  <rdf:li rdf:parseType="Resource"><pdfaProperty:name>ConformanceLevel</pdfaProperty:name><pdfaProperty:valueType>Text</pdfaProperty:valueType><pdfaProperty:category>external</pdfaProperty:category><pdfaProperty:description>The conformance level of the embedded XML document</pdfaProperty:description></rdf:li>
                </rdf:Seq></pdfaSchema:property>
              </rdf:li></rdf:Bag></pdfaExtension:schemas>
            </rdf:Description>
            <rdf:Description rdf:about="" xmlns:fx="urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#">
              <fx:DocumentType>INVOICE</fx:DocumentType><fx:DocumentFileName>factur-x.xml</fx:DocumentFileName><fx:Version>1.0</fx:Version><fx:ConformanceLevel>EN 16931</fx:ConformanceLevel>
            </rdf:Description>
            """;
        return $"""
            <?xpacket begin="{'\uFEFF'}" id="W5M0MpCehiHzreSzNTczkc9d"?>
            <x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
            <rdf:Description rdf:about="" xmlns:pdfaid="http://www.aiim.org/pdfa/ns/id/"><pdfaid:part>3</pdfaid:part><pdfaid:conformance>B</pdfaid:conformance></rdf:Description>
            <rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:format>application/pdf</dc:format>
              <dc:title><rdf:Alt><rdf:li xml:lang="x-default">{s(info.Title)}</rdf:li></rdf:Alt></dc:title>
              <dc:creator><rdf:Seq><rdf:li>{s(info.Author)}</rdf:li></rdf:Seq></dc:creator>
            </rdf:Description>
            <rdf:Description rdf:about="" xmlns:xmp="http://ns.adobe.com/xap/1.0/"><xmp:CreatorTool>{s(info.Creator)}</xmp:CreatorTool><xmp:CreateDate>{datum}</xmp:CreateDate><xmp:ModifyDate>{datum}</xmp:ModifyDate></rdf:Description>
            <rdf:Description rdf:about="" xmlns:pdf="http://ns.adobe.com/pdf/1.3/"><pdf:Producer>{s(info.Producer)}</pdf:Producer></rdf:Description>
            {zugferd}
            </rdf:RDF></x:xmpmeta>
            <?xpacket end="w"?>
            """;
    }

    internal static byte[] Ressource(string name)
    {
        using var quelle = typeof(PdfA3).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"{name} fehlt.");
        var daten = new byte[quelle.Length];
        quelle.ReadExactly(daten);
        return daten;
    }
}
