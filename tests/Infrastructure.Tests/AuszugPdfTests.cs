using OwnLedger.Application;
using OwnLedger.Application.Bank;
using OwnLedger.Infrastructure.Bank;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Writer;

namespace OwnLedger.Infrastructure.Tests;

/// <summary>Nachgebaute Auszüge mit erfundenen Inhalten. Zellen sind mit | getrennt, jede steht in ihrer Spalte.</summary>
public class AuszugPdfTests
{
    private static readonly double[] Spalten = [40, 150, 330, 410, 490];

    internal static byte[] Pdf(params string[][] seiten)
    {
        using var b = new PdfDocumentBuilder();
        // Die eingebauten PDF-Schriften kennen kein Eurozeichen.
        using var datei = typeof(Kontoauszug).Assembly.GetManifestResourceStream("Inter-Regular.ttf")!;
        using var puffer = new MemoryStream();
        datei.CopyTo(puffer);
        var schrift = b.AddTrueTypeFont(puffer.ToArray());
        foreach (var zeilen in seiten)
        {
            var seite = b.AddPage(PageSize.A4);
            for (var i = 0; i < zeilen.Length; i++)
            {
                var zellen = zeilen[i].Split('|');
                for (var s = 0; s < zellen.Length; s++) if (zellen[s].Length > 0) seite.AddText(zellen[s], 9, new(Spalten[s], 780 - 14 * i), schrift);
            }
        }
        return b.Build();
    }

    private static (List<(string, long, string)> Umsaetze, string Hinweis) Lesen(byte[] pdf)
    {
        var t = Kontoauszug.Lesen(pdf);
        return ([.. Kontoauszug.Umwandeln(t, Kontoauszug.Raten(t.Spalten)).Select(u => (u.Tag.ToString("dd.MM.yyyy", null), u.Betrag.Cent, u.Partner))], t.Hinweis);
    }

    private static readonly List<(string, long, string)> Erwartet = [("01.03.2026", -1000, "Hosting AG"), ("02.03.2026", 125050, "Payment from Erika"), ("15.03.2026", -50000, "To Max")];

    [Fact]
    public void EnglischerAuszugMitKontostandUndMehrerenSeiten()
    {
        var (umsaetze, hinweis) = Lesen(Pdf(
        [
            "EUR Statement", "Generated on the 1 Apr 2026", "Balance summary", "Product|Opening balance|Money out|Money in|Closing balance", "Account|€100.00|€510.00|€1,250.50|€840.50", "",
            "Account transactions from 1 March 2026 to 31 March 2026", "Date|Description|Money out|Money in|Balance",
            "Mar 1, 2026|Hosting AG|€10.00||€90.00", "|To: Hosting AG, Berlin", "|Card: 1234**5678", "Mar 2, 2026|Payment from Erika||€1,250.50|€1,340.50", "|Reference: RE 2026-0001", "", "", "Revolut Bank UAB, 12.34",
        ],
        [
            "EUR Statement", "Date|Description|Money out|Money in|Balance", "Mar 15, 2026|To Max|€500.00||€840.50", "",
            "Pending from 1 March 2026 to 31 March 2026", "Start date|Description|Money out|Money in", "Mar 30, 2026|Offen|€5.00",
            "Reverted from 1 March 2026 to 31 March 2026", "Start date|Description|Money out|Money in", "Mar 20, 2026|Zurück|€7.00",
        ]));
        Assert.Equal(Erwartet, umsaetze);
        Assert.Contains("passen zu den Kontoständen", hinweis);
    }

    [Fact]
    public void ZusatzzeilenStehenImVerwendungszweckFusszeilenNicht()
    {
        var t = Kontoauszug.Lesen(Pdf(["Date|Description|Money out|Money in|Balance", "2 Mar 2026|Payment from Erika||€50.00|€50.00", "|Reference: RE 2026-0001", "Revolut Bank UAB"]));
        Assert.Equal("Payment from Erika Reference: RE 2026-0001", t.Zeilen.Single()[2]);
    }

    /// <summary>Auch ohne bekannte Überschriften verrät der Kontostand die Richtung, egal in welcher Reihenfolge.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DerKontostandBestimmtDieRichtung(bool neuesteZuerst)
    {
        string[] zeilen = ["1. März 2026|Hosting AG|10,00 €||90,00 €", "2. März 2026|Payment from Erika||1.250,50 €|1.340,50 €", "15. März 2026|To Max|500,00 €||840,50 €"];
        var (umsaetze, _) = Lesen(Pdf(["Anfang|100,00 €", "Tag|Was|Spalte A|Spalte B|Stand", .. neuesteZuerst ? zeilen.Reverse() : zeilen]));
        Assert.Equal(Erwartet, umsaetze.OrderBy(u => u.Item1));
    }

    [Theory]
    [InlineData("01.03.2026|Hosting AG|-10,00 EUR", "02.03.2026|Payment from Erika|1.250,50 EUR", "15.03.2026|To Max|-500,00 EUR")]
    [InlineData("01.03.2026 01.03.2026|Hosting AG|10,00 S", "02.03.2026 02.03.2026|Payment from Erika|1.250,50 H", "15.03.2026 16.03.2026|To Max|500,00 S")]
    [InlineData("01.03.26|Hosting AG|10,00-", "02.03.26|Payment from Erika|1.250,50+", "15.03.26|To Max|500,00-")]
    public void AuszuegeOhneKontostand(params string[] zeilen)
    {
        var (umsaetze, hinweis) = Lesen(Pdf(["Kontoauszug", "01.03.2026|Alter Kontostand|100,00", .. zeilen, "31.03.2026|Neuer Kontostand|840,50"]));
        Assert.Equal(Erwartet, umsaetze);
        Assert.Contains("keine Kontostände", hinweis);
    }

    [Fact]
    public void FehlendeZeilenFallenAuf()
    {
        var (_, hinweis) = Lesen(Pdf(["Date|Description|Money out|Money in|Balance", "Mar 1, 2026|A|€10.00||€90.00", "Mar 15, 2026|B|€500.00||€840.50"]));
        Assert.StartsWith("Achtung: An 1 Stelle", hinweis);
    }

    [Fact]
    public void FremdeWaehrungZaehltNicht() =>
        Assert.Equal([("02.03.2026", 5000L, "A")], Lesen(Pdf(["Date|Description|Money out|Money in|Balance", "Mar 1, 2026|Dollar||$20.00|$20.00", "Mar 2, 2026|A||€50.00|€50.00"])).Umsaetze);

    [Fact]
    public void UnklaresWirdNichtGeraten()
    {
        Assert.Contains("Eingang oder Ausgang", Assert.Throws<FachlicherFehler>(() => Lesen(Pdf(["01.03.2026|Hosting AG|10,00"]))).Message);
        Assert.Contains("keine Umsätze", Assert.Throws<FachlicherFehler>(() => Lesen(Pdf(["Vielen Dank"]))).Message);
        Assert.Contains("keinen Text", Assert.Throws<FachlicherFehler>(() => Lesen(Pdf([]))).Message);
        Assert.Contains("nicht lesen", Assert.Throws<FachlicherFehler>(() => Lesen("%PDF-1.7"u8.ToArray())).Message);
    }

    [Fact]
    public void DerselbeUmsatzAusPdfUndCsvKommtNurEinmal()
    {
        using var t = new Testbuch();
        var import = new Bankimport(t.Datenbank, t.Buchungen, new OwnLedger.Infrastructure.Rechnungen.Rechnungsverwaltung(t.Datenbank, t.Stammdaten, t.Speicher, new RechnungTests.Geraet(), TimeProvider.System));
        Einleseergebnis einlesen(byte[] datei) { var tabelle = import.Lesen(datei); return import.Einlesen(t.Bank, tabelle, import.Zuordnung(tabelle)); }
        var pdf = Pdf(["Date|Description|Money out|Money in|Balance", "Mar 1, 2026|Hosting AG|€10.00||€90.00", "|Card: 1234", "Mar 1, 2026|Hosting AG|€10.00||€80.00", "|Card: 1234"]);
        Assert.Equal(new(2, 0, 0), einlesen(pdf));
        Assert.Equal(new(0, 2, 0), einlesen(pdf));
        // Die dritte gleiche Zahlung ist neu, die ersten beiden sind schon da.
        var zeile = "2026-03-01 10:00:00,Hosting AG,-10.00,EUR,COMPLETED\n";
        Assert.Equal(new(1, 2, 0), einlesen(System.Text.Encoding.UTF8.GetBytes("Completed Date,Description,Amount,Currency,State\n" + zeile + zeile + zeile)));
    }
}
