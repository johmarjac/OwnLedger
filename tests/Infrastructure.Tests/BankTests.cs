using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml;
using OwnLedger.Application;
using OwnLedger.Application.Bank;
using OwnLedger.Domain;
using OwnLedger.Domain.Buchen;
using OwnLedger.Domain.Rechnungen;
using OwnLedger.Domain.Stammdaten;
using OwnLedger.Domain.Steuern;
using OwnLedger.Infrastructure.Auswertungen;
using OwnLedger.Infrastructure.Bank;
using OwnLedger.Infrastructure.Buchen;
using OwnLedger.Infrastructure.Daten;
using OwnLedger.Infrastructure.Rechnungen;

namespace OwnLedger.Infrastructure.Tests;

public class BankTests
{
    private static byte[] Ansi(string t) => CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetBytes(t);
    private static byte[] Utf8(string t) => [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(t)];

    /// <summary>Aufbau wie bei verbreiteten Banken, Inhalte erfunden.</summary>
    public static TheoryData<string, byte[]> Dateien() => new()
    {
        { "Sparkasse", Ansi("\"Auftragskonto\";\"Buchungstag\";\"Valutadatum\";\"Buchungstext\";\"Verwendungszweck\";\"Beguenstigter/Zahlungspflichtiger\";\"Kontonummer/IBAN\";\"BIC (SWIFT-Code)\";\"Betrag\";\"Waehrung\";\"Info\"\r\n\"DE1\";\"15.03.26\";\"15.03.26\";\"GUTSCHRIFT\";\"RE 2026-0001\";\"Müller GmbH\";\"DE89370400440532013000\";\"X\";\"1.190,00\";\"EUR\";\"Umsatz gebucht\"\r\n\"DE1\";\"16.03.26\";\"16.03.26\";\"LASTSCHRIFT\";\"Strom; März\";\"Stadtwerke\";\"DE02120300000000202051\";\"X\";\"-59,5\";\"EUR\";\"Umsatz gebucht\"\r\n") },
        { "Mit Vorspann", Utf8("Umsatzanzeige;Datei erstellt am: 20.03.2026 10:00\n\nIBAN;DE12\nKunde;Erika\nSaldo;1.000,00;EUR\n\nBuchung;Wertstellungsdatum;Auftraggeber/Empfänger;Buchungstext;Verwendungszweck;Saldo;Währung;Betrag;Währung\n15.03.2026;15.03.2026;Müller GmbH;Gutschrift;RE 2026-0001;2.190,00;EUR;1.190,00;EUR\n16.03.2026;16.03.2026;Stadtwerke;Lastschrift;\"Strom; März\";2.130,50;EUR;-59,50;EUR\n") },
        { "Soll und Haben getrennt", Utf8("Buchungstag;Begünstigter/Auftraggeber;Begünstigter / Auftraggeber;Verwendungszweck;Soll;Haben;Währung\n15.03.2026;;Müller GmbH;RE 2026-0001;;1.190,00;EUR\n16.03.2026;;Stadtwerke;Strom; -59,50;;EUR\nKontostand;20.03.2026;;;;;\n") },
        { "Kennzeichen", Utf8("Buchungstag;Empfänger;Verwendungszweck;Umsatz;Soll/Haben\n15.03.2026;Müller GmbH;RE 2026-0001;1.190,00;H\n16.03.2026;Stadtwerke;Strom;59,50;S\n") },
        { "Englisch", Utf8("\"Date\",\"Payee\",\"Payment reference\",\"Amount (EUR)\"\n\"2026-03-15\",\"Müller GmbH\",\"RE 2026-0001\",\"1,190.00\"\n\"2026-03-16\",\"Stadtwerke\",\"Strom\",\"-59.5\"\n") },
    };

    [Theory]
    [MemberData(nameof(Dateien))]
    public void DateienVerschiedenerBankenWerdenErkannt(string bank, byte[] datei)
    {
        Assert.NotEmpty(bank);
        using var t = new Testbuch();
        var import = Import(t, out _);
        var tabelle = import.Lesen(datei);
        var umsaetze = import.Umwandeln(tabelle, import.Zuordnung(tabelle));
        Assert.Equal([(new DateOnly(2026, 3, 15), 119000L), (new DateOnly(2026, 3, 16), -5950L)], umsaetze.Select(u => (u.Tag, u.Betrag.Cent)));
        Assert.Contains("RE 2026-0001", umsaetze[0].Zweck);
        if (bank != "Soll und Haben getrennt") Assert.Equal("Müller GmbH", umsaetze[0].Partner);
    }

    [Fact]
    public void UnlesbaresWirdGemeldetStattGeraten()
    {
        using var t = new Testbuch();
        var import = Import(t, out _);
        Assert.Throws<FachlicherFehler>(() => import.Lesen(Utf8("Hallo Welt")));
        Assert.Throws<FachlicherFehler>(() => import.Lesen([0, 1, 2, 255]));
        var tabelle = import.Lesen(Utf8("Datum;Betrag;Zweck\n15.03.2026;12,345;x\n"));
        Assert.Contains("Zeile 1", Assert.Throws<FachlicherFehler>(() => import.Umwandeln(tabelle, import.Zuordnung(tabelle))).Message);
        tabelle = import.Lesen(Utf8("Datum;Betrag;Zweck\n31.02.2026;12,34;x\n"));
        Assert.Contains("Datum", Assert.Throws<FachlicherFehler>(() => import.Umwandeln(tabelle, import.Zuordnung(tabelle))).Message);
        // Eine von Hand geänderte Zuordnung gilt beim nächsten Mal wieder.
        tabelle = import.Lesen(Utf8("Datum;Betrag;Alt\n15.03.2026;12,34;Text\n"));
        import.Einlesen(t.Bank, tabelle, import.Zuordnung(tabelle) with { Zweck = 2 });
        Assert.Equal(2, import.Zuordnung(tabelle).Zweck);
        Assert.Equal("Text", import.Offene().Single().Umsatz.Zweck);
    }

    /// <summary>Gebühren stehen hier neben dem Betrag. Übersieht der Import sie, stimmt der Kontostand nicht.</summary>
    [Theory]
    [InlineData("Type,Product,Started Date,Completed Date,Description,Amount,Fee,Currency,State,Balance\nTOPUP,Pro,2026-03-14 10:00:00,2026-03-15 09:00:00,Payment from Erika,100.00,1.50,EUR,COMPLETED,98.50\nCARD_PAYMENT,Pro,2026-03-15 10:00:00,2026-03-16 09:00:00,Hosting,-10.00,0.00,EUR,COMPLETED,88.50\nCARD_PAYMENT,Pro,2026-03-16 10:00:00,,Offen,-5.00,0.00,EUR,PENDING,\nCARD_PAYMENT,Pro,2026-03-16 10:00:00,2026-03-16 11:00:00,Zurück,-7.00,0.00,EUR,REVERTED,\nEXCHANGE,Pro,2026-03-16 10:00:00,2026-03-16 11:00:00,Dollar,20.00,0.00,USD,COMPLETED,20.00\n", 3)]
    [InlineData("\"Datum\",\"Uhrzeit\",\"Name\",\"Typ\",\"Status\",\"Währung\",\"Brutto\",\"Gebühr\",\"Netto\",\"Betreff\"\n\"15.03.2026\",\"10:00\",\"Payment from Erika\",\"Zahlung\",\"Abgeschlossen\",\"EUR\",\"100,00\",\"-1,50\",\"98,50\",\"Spiel\"\n\"16.03.2026\",\"10:00\",\"Hosting\",\"Zahlung\",\"Abgeschlossen\",\"EUR\",\"-10,00\",\"0,00\",\"-10,00\",\"Server\"\n\"16.03.2026\",\"10:00\",\"Max\",\"Zahlung\",\"Ausstehend\",\"EUR\",\"5,00\",\"0,00\",\"5,00\",\"Spiel\"\n", 1)]
    public void GebuehrenVonZahlungsdienstenWerdenEigeneUmsaetze(string datei, int uebersprungen)
    {
        using var t = new Testbuch();
        var import = Import(t, out _);
        var tabelle = import.Lesen(Utf8(datei));
        var zuordnung = import.Zuordnung(tabelle);
        var umsaetze = import.Umwandeln(tabelle, zuordnung);
        Assert.Equal([(new DateOnly(2026, 3, 15), 10000L, "Payment from Erika"), (new DateOnly(2026, 3, 15), -150L, "Gebühr"), (new DateOnly(2026, 3, 16), -1000L, "Hosting")], umsaetze.Select(u => (u.Tag, u.Betrag.Cent, u.Partner)));
        Assert.Equal(uebersprungen, import.Uebersprungen(tabelle, zuordnung));
    }

    private static byte[] Excel(string zeilen, string blatt = "worksheets/sheet1.xml")
    {
        using var ziel = new MemoryStream();
        using (var zip = new ZipArchive(ziel, ZipArchiveMode.Create))
        {
            void teil(string name, string inhalt) { using var w = new StreamWriter(zip.CreateEntry(name).Open()); w.Write(inhalt); }
            teil("xl/workbook.xml", "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"Leer\" sheetId=\"1\" r:id=\"a\"/><sheet name=\"Umsätze\" sheetId=\"2\" r:id=\"b\"/></sheets></workbook>");
            teil("xl/_rels/workbook.xml.rels", $"<Relationships><Relationship Id=\"a\" Target=\"worksheets/leer.xml\"/><Relationship Id=\"b\" Target=\"{blatt}\"/></Relationships>");
            teil("xl/styles.xml", "<styleSheet><numFmts><numFmt numFmtId=\"164\" formatCode=\"dd.mm.yyyy hh:mm\"/><numFmt numFmtId=\"165\" formatCode=\"#,##0.00 [$EUR-d]\"/></numFmts><cellXfs><xf numFmtId=\"0\"/><xf numFmtId=\"164\"/><xf numFmtId=\"14\"/><xf numFmtId=\"165\"/></cellXfs></styleSheet>");
            teil("xl/sharedStrings.xml", "<sst><si><t>Datum</t></si><si><r><t>Be</t></r><r><t>trag</t></r></si><si><t>Name</t></si><si><t>Müller</t></si></sst>");
            teil("xl/worksheets/leer.xml", "<worksheet><sheetData/></worksheet>");
            teil("xl/worksheets/sheet1.xml", $"<worksheet><sheetData>{zeilen}</sheetData></worksheet>");
        }
        return ziel.ToArray();
    }

    [Fact]
    public void ExcelDateienWerdenGelesen()
    {
        using var t = new Testbuch();
        var import = Import(t, out _);
        IReadOnlyList<Kontoumsatz> lies(byte[] datei) { var x = import.Lesen(datei); return import.Umwandeln(x, import.Zuordnung(x)); }
        const string Kopf = "<row><c r=\"A1\" t=\"inlineStr\"><is><t>Kontoauszug</t></is></c></row><row><c r=\"A3\" t=\"s\"><v>0</v></c><c r=\"C3\" t=\"s\"><v>1</v></c><c r=\"D3\" t=\"s\"><v>2</v></c></row>";
        // 46096 ist der 15.03.2026. Spalte B fehlt, Datum mit Uhrzeit, ungenaue Kommazahl, ganze Zahl, Datum als Text.
        var umsaetze = lies(Excel(Kopf + "<row><c r=\"A4\" s=\"1\"><v>46096.979</v></c><c r=\"C4\" s=\"3\"><v>98.499999999999996</v></c><c r=\"D4\" t=\"s\"><v>3</v></c></row><row><c r=\"A5\" s=\"2\"><v>46097</v></c><c r=\"C5\"><v>-1234</v></c></row><row><c r=\"A6\" t=\"str\"><v>17. März 2026</v></c><c r=\"C6\" t=\"str\"><v>5.00</v></c></row>"));
        Assert.Equal([(new DateOnly(2026, 3, 15), 9850L, "Müller"), (new DateOnly(2026, 3, 16), -123400L, ""), (new DateOnly(2026, 3, 17), 500L, "")], umsaetze.Select(u => (u.Tag, u.Betrag.Cent, u.Partner)));

        Assert.Throws<FachlicherFehler>(() => import.Lesen(Excel("")));
        Assert.Throws<FachlicherFehler>(() => import.Lesen(Excel("<row><kaputt>")));
        Assert.Throws<FachlicherFehler>(() => import.Lesen(Excel(Kopf, "fehlt.xml")));
        Assert.Contains("PDF", Assert.Throws<FachlicherFehler>(() => import.Lesen("%PDF-1.7"u8.ToArray())).Message);
    }

    private static string Ntry(string betrag, string richtung, string details, string mehr = "") =>
        $"<Ntry><Amt Ccy=\"EUR\">{betrag}</Amt><CdtDbtInd>{richtung}</CdtDbtInd>{(mehr.Contains("<Sts>") ? "" : "<Sts><Cd>BOOK</Cd></Sts>")}{mehr}<BookgDt><Dt>2026-03-15</Dt></BookgDt>{details}<AddtlNtryInf>SEPA</AddtlNtryInf></Ntry>";

    private static byte[] CamtDatei(params string[] umsaetze) =>
        Utf8($"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<Document xmlns=\"urn:iso:std:iso:20022:tech:xsd:camt.053.001.08\"><BkToCstmrStmt><Stmt>{string.Concat(umsaetze)}</Stmt></BkToCstmrStmt></Document>");

    [Fact]
    public void KontoauszuegeImFormatCamt()
    {
        using var t = new Testbuch();
        var import = Import(t, out _);
        IReadOnlyList<Kontoumsatz> lies(byte[] datei) { var x = import.Lesen(datei); return import.Umwandeln(x, import.Zuordnung(x)); }
        var datei = CamtDatei(
            Ntry("1190.00", "CRDT", "<NtryDtls><TxDtls><RltdPties><Dbtr><Pty><Nm>Müller &amp; Co</Nm></Pty></Dbtr><DbtrAcct><Id><IBAN>DE89370400440532013000</IBAN></Id></DbtrAcct><Cdtr><Pty><Nm>Ich</Nm></Pty></Cdtr></RltdPties><RmtInf><Ustrd>RE 2026-</Ustrd><Ustrd>0001</Ustrd></RmtInf></TxDtls></NtryDtls>"),
            // Sammelüberweisung mit Einzelbeträgen
            Ntry("30", "DBIT", "<NtryDtls><TxDtls><AmtDtls><TxAmt><Amt Ccy=\"EUR\">10.5</Amt></TxAmt></AmtDtls><RltdPties><Cdtr><Nm>A</Nm></Cdtr></RltdPties></TxDtls><TxDtls><Amt Ccy=\"EUR\">19.50</Amt><RltdPties><Cdtr><Nm>B</Nm></Cdtr></RltdPties></TxDtls></NtryDtls>"),
            // Zurückgegebene Lastschrift: Das Geld kommt vom ursprünglichen Empfänger zurück.
            Ntry("5.00", "CRDT", "<NtryDtls><TxDtls><RltdPties><Dbtr><Nm>Ich</Nm></Dbtr><Cdtr><Nm>Verein</Nm></Cdtr></RltdPties></TxDtls></NtryDtls>", "<RvslInd>true</RvslInd>"),
            Ntry("99.00", "DBIT", "", "<Sts>PDNG</Sts>"));
        var umsaetze = lies(datei);
        Assert.Equal([("Müller & Co", 119000L, "RE 2026-0001"), ("A", -1050L, "SEPA"), ("B", -1950L, "SEPA"), ("Verein", 500L, "SEPA")], umsaetze.Select(u => (u.Partner, u.Betrag.Cent, u.Zweck)));
        Assert.Equal((new DateOnly(2026, 3, 15), "DE89370400440532013000"), (umsaetze[0].Tag, umsaetze[0].Iban));

        using var speicher = new MemoryStream();
        using (var zip = new ZipArchive(speicher, ZipArchiveMode.Create, true))
            foreach (var name in new[] { "a.xml", "b.xml" }) using (var s = zip.CreateEntry(name).Open()) s.Write(datei);
        Assert.Equal(8, lies(speicher.ToArray()).Count);
        Assert.Throws<FachlicherFehler>(() => import.Lesen(CamtDatei()));
        Assert.Throws<FachlicherFehler>(() => import.Lesen("<html/>"u8.ToArray()));
        Assert.Throws<FachlicherFehler>(() => import.Lesen(CamtDatei(Ntry("5.00", "CRDT", "").Replace("EUR", "USD"))));
        Assert.Throws<FachlicherFehler>(() => import.Lesen(Utf8("<!DOCTYPE a [<!ENTITY x SYSTEM \"file:///etc/passwd\">]><a>&x;</a>")));
    }

    [Fact]
    public void UeberschneidendeDateienLegenNichtsDoppeltAn()
    {
        using var t = new Testbuch();
        var import = Import(t, out _);
        Einleseergebnis ein(string zeilen) { var x = import.Lesen(Utf8("Datum;Betrag;Zweck\n" + zeilen)); return import.Einlesen(t.Bank, x, import.Zuordnung(x)); }
        // Zwei gleiche Zahlungen an einem Tag sind zwei Umsätze.
        Assert.Equal(new(3, 0, 1), ein("31.12.2025;5,00;alt\n01.03.2026;-3,50;Parken\n01.03.2026;-3,50;Parken\n02.03.2026;10,00;x\n"));
        Assert.Equal(new(1, 3, 0), ein("01.03.2026;-3,50;Parken\n01.03.2026;-3,50;Parken\n02.03.2026;10,00;x\n03.03.2026;10,00;x\n"));
        Assert.Equal(4, import.Offene().Count);
    }

    [Fact]
    public void VorschlaegeFindenRechnungenAusgabenUndWiederkehrendes()
    {
        using var t = new Testbuch();
        var import = Import(t, out var rechnungen);
        t.Stammdaten.Speichern(new Steuerstatus(new(2026, 1, 1), Besteuerung.Regelbesteuerung, Versteuerungsart.Ist, Voranmeldung.Monatlich));
        t.Stammdaten.Speichern(new Unternehmen("Ich", "", "Weg 1", "12345", "Ort", "12/345/67890"));
        var kunde = t.Stammdaten.Speichern(new Kontakt(0, "Müller & Söhne GmbH", true, false, "", "Weg 2", "12345", "Ort"));
        long rechnung(decimal netto)
        {
            var id = rechnungen.Speichern(new Rechnung(0, new(2026, 3, 1), new(2026, 3, 1), null, 14, Steuerfall.Steuerpflichtig, [new("x", 1, Einheit.Stueck, netto, 19, t.Kategorie("Dienstleistungen"))], kunde));
            rechnungen.Festschreiben(id);
            return id;
        }
        var (r1, r2) = (rechnung(1000), rechnung(500));
        var strom = t.Stammdaten.Speichern(new Kontakt(0, "Stadtwerke", false, true));
        var offen = t.Buchungen.Speichern(t.Neu(Buchungsart.Ausgabe, "2026-03-02", "Strom", 5950, "Strom, Heizung, Reinigung") with { Datum = null, GeldkontoId = null, Belegdatum = new(2026, 3, 2), KontaktId = strom });
        var fertig = t.Buchungen.Speichern(t.Neu(Buchungsart.Ausgabe, "2026-03-08", "Papier", 1190, "Bürobedarf und Arbeitsmittel"));

        void ein(string zeilen) { var x = import.Lesen(Utf8("Datum;Betrag;Name;Zweck\n" + zeilen)); import.Einlesen(t.Bank, x, import.Zuordnung(x)); }
        ein("10.03.2026;700,00;Irgendwer;Rechnung 2026 0001 Teil 1\n10.03.2026;595,00;MUELLER SOEHNE;Danke\n11.03.2026;-59,50;Stadtwerke Ort;Abschlag\n11.03.2026;-11,90;Laden;Karte\n12.03.2026;-11,90;Laden;Karte\n12.03.2026;-20,00;Hoster;April\n");
        var o = import.Offene();
        Assert.Equal([Vorschlagsart.Rechnung, Vorschlagsart.Rechnung, Vorschlagsart.OffeneAusgabe, Vorschlagsart.Vorhanden, null, null], o.Select(u => u.Vorschlag?.Art));
        Assert.Equal((r1, r2, offen, fertig), (o[0].Vorschlag!.RechnungId!.Value, o[1].Vorschlag!.RechnungId!.Value, o[2].Vorschlag!.BuchungId!.Value, o[3].Vorschlag!.BuchungId!.Value));
        Assert.StartsWith("Teilzahlung", o[0].Vorschlag!.Text);
        foreach (var u in o.Take(4)) import.Uebernehmen(u);
        Assert.Equal((49000L, 0L), (rechnungen.Lesen(r1).Offen.Cent, rechnungen.Lesen(r2).Offen.Cent));
        Assert.Equal(new DateOnly(2026, 3, 11), t.Buchungen.Lesen(offen).Datum);
        Assert.Equal(4, t.Buchungen.Alle().Count);

        // Einmal von Hand erfasst, wird es beim nächsten Mal vorgeschlagen.
        import.Zuordnen(o[5].Id, t.Buchungen.Speichern(t.Neu(Buchungsart.Ausgabe, "2026-03-12", "Hosting", 2000, "Software und EDV")));
        ein("12.04.2026;-23,80;Hoster;Mai\n");
        var naechster = import.Offene()[^1];
        Assert.Equal(Vorschlagsart.WieZuletzt, naechster.Vorschlag!.Art);
        var neu = t.Buchungen.Lesen(import.Uebernehmen(naechster));
        Assert.Equal((new DateOnly(2026, 4, 12), 2380L, 380L), (neu.Datum, neu.Betrag.Cent, neu.Positionen[0].Steuer.Cent));

        // Nach einem Storno ist der Umsatz wieder offen, nach dem Löschen auch.
        t.Buchungen.Stornieren(neu.Id);
        t.Buchungen.Loeschen(fertig);
        Assert.Equal(3, import.Offene().Count);
        import.Ignorieren(import.Offene()[0].Id);
        Assert.Equal(2, import.Offene().Count);
        Assert.Equal(1, import.IgnorierteZurueckholen());
    }

    [Theory]
    [InlineData("Rechnung RE-2026-0012 vom", "RE-2026-0012", true)]
    [InlineData("RE 2026 0012", "RE-2026-0012", true)]
    [InlineData("RE-2026-00123", "RE-2026-0012", false)]
    [InlineData("12026-0012", "2026-0012", false)]
    [InlineData("irgendwas", "12", false)]
    public void RechnungsnummernWerdenGanzVerglichen(string zweck, string nummer, bool erwartet) => Assert.Equal(erwartet, Bankimport.EnthaeltNummer(zweck, nummer));

    private sealed class Lesegeraet : IGeraet
    {
        private readonly EinfachesGeraet _sonst = new();
        public string Name => "Test";
        public Task<string?> BiometrieHindernis() => _sonst.BiometrieHindernis();
        public bool HatSchluessel(Guid tresor) => false;
        public Task SchluesselHinterlegen(Guid tresor, byte[] schluessel) => Task.CompletedTask;
        public Task<byte[]?> SchluesselHolen(Guid tresor) => _sonst.SchluesselHolen(tresor);
        public void SchluesselVergessen(Guid tresor) { }
        public bool HatKamera => false;
        public Task<byte[]?> FotoAufnehmen() => _sonst.FotoAufnehmen();
        public Task<IReadOnlyList<byte[]>?> PdfAnzeigen(byte[] pdf, int hoechstensSeiten) => Task.FromResult<IReadOnlyList<byte[]>?>([[1], [2]]);
        public bool ErkenntText { get; set; }
        public Task<string?> TextErkennen(byte[] bild) => Task.FromResult<string?>($"Baumarkt {bild.Length} Schrauben");
    }

    [Fact]
    public async Task BelegeWerdenUeberIhrenTextGefunden()
    {
        using var t = new Testbuch();
        Import(t, out var rechnungen);
        t.Stammdaten.Speichern(new Steuerstatus(new(2026, 1, 1), Besteuerung.Regelbesteuerung, Versteuerungsart.Ist, Voranmeldung.Monatlich));
        t.Stammdaten.Speichern(new Unternehmen("Ich", "", "Weg 1", "12345", "Ort", "12/345/67890"));
        var kunde = t.Stammdaten.Speichern(new Kontakt(0, "Müller & Söhne GmbH", true, false, "", "Weg 2", "12345", "Ort"));
        rechnungen.Festschreiben(rechnungen.Speichern(new Rechnung(0, new(2026, 3, 1), new(2026, 3, 1), null, 14, Steuerfall.Steuerpflichtig, [new("Beratung", 1, Einheit.Stueck, 1000, 19, t.Kategorie("Dienstleistungen"))], kunde)));
        var geraet = new Lesegeraet();
        var texte = new Belegtexte(t.Datenbank, t.Belege, geraet);
        byte[] foto = [0xFF, 0xD8, 0xFF, 0xE0, 1];
        var bild = t.Belege.Aufnehmen("IMG_1.jpg", foto);
        var gescannt = t.Belege.Aufnehmen("scan.pdf", "%PDF-1.4 ohne Text"u8.ToArray());
        await texte.Erschliessen();
        // Den Text eigener Rechnungen liest jedes Gerät, Fotos nur eines mit Texterkennung.
        Assert.Equal(1, t.Datenbank.Lesen(a => a.Wert<long>("SELECT count(*) FROM beleg_text")));
        Assert.True(Assert.Single(t.Belege.Suchen("beratung")).IstRechnung);
        Assert.Empty(t.Belege.Suchen("schrauben"));

        geraet.ErkenntText = true;
        texte = new Belegtexte(t.Datenbank, t.Belege, geraet);
        await texte.Erschliessen();
        Assert.Equal(new[] { bild.Id, gescannt.Id }.Order(), t.Belege.Suchen("SCHRAUBEN baumarkt").Select(b => b.Id).Order());
        Assert.Contains("Baumarkt", texte.Text(bild.Id));
        // Neue Belege kommen ohne weiteren Anstoß dazu.
        t.Belege.Aufnehmen("IMG_2.jpg", [.. foto, 2]);
        await texte.Erschliessen();
        Assert.Equal(3, t.Belege.Suchen("schrauben").Count);
        t.Belege.Loeschen(bild.Id);
        Assert.Equal("", texte.Text(bild.Id));
        // Bei gesperrtem Tresor endet das Erschließen still.
        using var gesperrt = new Datenbank();
        await new Belegtexte(gesperrt, t.Belege, geraet).Erschliessen();
    }

    [Fact]
    public async Task BelegtexteBehaltenIhreZeilen()
    {
        using var t = new Testbuch();
        var geraet = new Lesegeraet();
        var texte = new Belegtexte(t.Datenbank, t.Belege, geraet);
        var rechnung = t.Belege.Aufnehmen("rechnung.pdf", AuszugPdfTests.Pdf(["Druckerei Maier GmbH", "Rechnungsdatum|04.03.2026", "Netto|100,00 €", "Gesamtbetrag|119,00 €"]));
        Assert.Equal("Druckerei Maier GmbH\nRechnungsdatum 04.03.2026\nNetto 100,00 €\nGesamtbetrag 119,00 €", await texte.Zeilen(rechnung));
        var foto = t.Belege.Aufnehmen("IMG_1.jpg", [0xFF, 0xD8, 0xFF, 0xE0, 1]);
        Assert.Equal("", await texte.Zeilen(foto));
        geraet.ErkenntText = true;
        Assert.Equal("Baumarkt 5 Schrauben", await new Belegtexte(t.Datenbank, t.Belege, geraet).Zeilen(foto));
        Assert.Equal("", await new Belegtexte(t.Datenbank, t.Belege, geraet).Zeilen(t.Belege.Aufnehmen("leer.xml", "<?xml version=\"1.0\"?><a/>"u8.ToArray())));
    }

    private sealed class AusZip(ZipArchive zip) : XmlResolver
    {
        public override object GetEntity(Uri uri, string? rolle, Type? typ) => zip.GetEntry(Path.GetFileName(uri.LocalPath))!.Open();
    }

    [Fact]
    public void VollexportEnthaeltAllesLesbarUndPruefbar()
    {
        using var t = new Testbuch();
        Import(t, out var rechnungen);
        var anlagen = new Anlagenverwaltung(t.Datenbank, t.Buchungen, t.Stammdaten);
        var dienst = new Auswertungsdienst(t.Datenbank, t.Buchungen, t.Stammdaten, rechnungen, anlagen, TimeProvider.System);
        var id = t.Buchungen.Speichern(t.Neu(Buchungsart.Ausgabe, "2026-03-08", "=GEFAHR();\"x\"", 1190, "Bürobedarf und Arbeitsmittel"));
        var original = "%PDF-1.4 Beleg"u8.ToArray();
        t.Belege.Zuordnen(t.Belege.Aufnehmen("a/b:c.pdf", original).Id, id);

        using var speicher = new MemoryStream();
        new Vollexport(t.Datenbank, t.Belege, t.Stammdaten, dienst, anlagen, TimeProvider.System).Schreiben(speicher);
        using var zip = new ZipArchive(speicher, ZipArchiveMode.Read);
        byte[] lies(ZipArchiveEntry e) { using var s = e.Open(); using var m = new MemoryStream(); s.CopyTo(m); return m.ToArray(); }

        Assert.Equal(original, lies(zip.Entries.Single(e => e.FullName.StartsWith("belege/", StringComparison.Ordinal))));
        using var json = JsonDocument.Parse(lies(zip.GetEntry("daten/alles.json")!));
        Assert.Equal("=GEFAHR();\"x\"", json.RootElement.GetProperty("buchung")[0].GetProperty("text").GetString());
        Assert.Contains("\"'=GEFAHR();\"\"x\"\"\"", Encoding.UTF8.GetString(lies(zip.GetEntry("daten/buchung.csv")!)));
        Assert.Contains("Gewinn;-11,90", Encoding.UTF8.GetString(lies(zip.GetEntry("auswertungen/2026-EUER.csv")!)));
        foreach (var tabelle in t.Datenbank.Lesen(a => a.Liste("SELECT name FROM sqlite_schema WHERE type='table' AND name NOT LIKE 'sqlite_%'", r => r.GetString(0))))
            Assert.NotNull(zip.GetEntry($"daten/{tabelle}.csv"));
        // Der Index muss der mitgelieferten DTD genügen und jede Tabelle mit ihren Spalten nennen.
        var regeln = new XmlReaderSettings { DtdProcessing = DtdProcessing.Parse, ValidationType = ValidationType.DTD, XmlResolver = new AusZip(zip) };
        var index = new XmlDocument { XmlResolver = null };
        using (var leser = XmlReader.Create(new MemoryStream(lies(zip.GetEntry("index.xml")!)), regeln, "zip:///index.xml")) index.Load(leser);
        foreach (XmlElement tabelle in index.GetElementsByTagName("Table"))
        {
            var kopf = Encoding.UTF8.GetString(lies(zip.GetEntry(tabelle["URL"]!.InnerText)!)).TrimStart('\uFEFF').Split("\r\n")[0].Split(';');
            Assert.Equal(kopf, tabelle["VariableLength"]!.ChildNodes.OfType<XmlElement>().Where(e => e.Name is "VariablePrimaryKey" or "VariableColumn").Select(e => e["Name"]!.InnerText));
        }
        Assert.Equal(zip.Entries.Count(e => e.FullName.StartsWith("daten/", StringComparison.Ordinal)) - 1, index.GetElementsByTagName("Table").Count);

        var summen = Encoding.UTF8.GetString(lies(zip.GetEntry("pruefsummen.sha256")!)).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(zip.Entries.Count - 1, summen.Length);
        Assert.All(summen, z => Assert.Equal(z[..64], Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(lies(zip.GetEntry(z[66..])!)))));
    }

    [Fact]
    public void AnlagenAusEinerBuchung()
    {
        using var t = new Testbuch();
        Import(t, out var rechnungen);
        var anlagen = new Anlagenverwaltung(t.Datenbank, t.Buchungen, t.Stammdaten);
        var auswertungen = new Auswertungsdienst(t.Datenbank, t.Buchungen, t.Stammdaten, rechnungen, anlagen, TimeProvider.System);
        t.Stammdaten.Speichern(new Steuerstatus(new(2026, 1, 1), Besteuerung.Regelbesteuerung, Versteuerungsart.Ist, Voranmeldung.Monatlich));
        t.Stammdaten.Speichern(new Steuerstatus(new(2027, 1, 1), Besteuerung.Kleinunternehmer, Versteuerungsart.Ist, Voranmeldung.Keine));
        const string kauf = "Anschaffung von Anlagegütern über 800 €";
        var id = t.Buchungen.Speichern(t.Neu(Buchungsart.Ausgabe, "2026-04-10", "Kamera", 428_400, kauf));
        var spaeter = t.Buchungen.Speichern(t.Neu(Buchungsart.Ausgabe, "2027-04-10", "Stativ", 119_000, kauf));
        // Mit Vorsteuerabzug zählt der Nettobetrag, für Kleinunternehmer der ganze.
        Assert.Equal([360_000L, 119_000L], anlagen.OhneAnlage().Select(b => anlagen.Vorlage(b).Kosten.Cent));

        var neu = anlagen.Vorlage(t.Buchungen.Lesen(id)) with { Jahre = 3 };
        Assert.Throws<FachlicherFehler>(() => anlagen.Speichern(neu with { Jahre = 0 }));
        var anlage = anlagen.Speichern(neu);
        Assert.Equal(neu with { Id = anlage }, anlagen.Alle().Single());
        Assert.Equal(spaeter, anlagen.OhneAnlage().Single().Id);
        var e = auswertungen.Eur(2026);
        Assert.Equal(["AfaBeweglich", "Vorsteuer"], e.Zeilen.Select(z => z.Feld.Schluessel));
        Assert.Equal(-90_000 - 68_400, e.Gewinn.Cent);
        var zeile = anlagen.Verzeichnis(2027).Single();
        Assert.Equal((270_000L, 0L, 120_000L, 0L, 150_000L), (zeile.Anfang.Cent, zeile.Zugang.Cent, zeile.Abschreibung.Cent, zeile.Abgang.Cent, zeile.Ende.Cent));

        anlagen.Speichern(neu with { Id = anlage, AbgangAm = new(2027, 6, 30) });
        Assert.Equal((60_000L, 210_000L, 0L), (anlagen.Verzeichnis(2027).Single().Abschreibung.Cent, anlagen.Verzeichnis(2027).Single().Abgang.Cent, anlagen.Verzeichnis(2027).Single().Ende.Cent));
        Assert.Empty(anlagen.Verzeichnis(2028));
        Assert.Contains("Kamera;2026-04-10;2027-06-30;3600,00", Encoding.UTF8.GetString(anlagen.AlsCsv(2027)));
        anlagen.Loeschen(anlage);
        Assert.Equal(2, anlagen.OhneAnlage().Count);
    }

    private static Bankimport Import(Testbuch t, out Rechnungsverwaltung rechnungen)
    {
        rechnungen = new Rechnungsverwaltung(t.Datenbank, t.Stammdaten, t.Speicher, new RechnungTests.Geraet(), TimeProvider.System);
        return new(t.Datenbank, t.Buchungen, rechnungen);
    }
}
