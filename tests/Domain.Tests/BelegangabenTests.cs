using OwnLedger.Domain.Buchen;

namespace OwnLedger.Domain.Tests;

/// <summary>Nachgebaute Belege mit erfundenen Inhalten.</summary>
public class BelegangabenTests
{
    private static readonly DateOnly Heute = new(2026, 6, 30);

    private static (long?, string?, string) Lesen(string text, params string[] bekannte)
    {
        var a = Belegangaben.Lesen(text, Heute, bekannte, "Testfirma", "Erika Muster");
        return (a.Betrag?.Cent, a.Datum?.ToString("yyyy-MM-dd", null), a.Lieferant);
    }

    [Fact]
    public void RechnungMitNettoSteuerUndBrutto() => Assert.Equal((11900L, "2026-03-04", "Druckerei Maier GmbH"), Lesen("""
        Druckerei Maier GmbH · Hauptstr. 1 · 12345 Musterstadt
        Erika Muster
        Testfirma
        Lieferdatum: 01.03.2026 Rechnungsdatum: 04.03.2026
        Pos Menge Preis Gesamt
        1 Flyer 2 50,00 100,00
        Gesamtbetrag netto 100,00 €
        zzgl. 19,00 % USt. 19,00 €
        Rechnungsbetrag 119,00 €
        Zahlbar bis 18.03.2026. Bei Zahlung bis 11.03.2026 abzgl. 2 % Skonto 116,62 €
        Musterbank AG IBAN DE00 1234 5678
        """));

    [Fact]
    public void KassenbonMitBargeldUndRueckgeld() => Assert.Equal((2347L, "2026-05-12", "REWE Markt"), Lesen("""
        REWE Markt
        Musterweg 5
        Milch 1,29 A
        Kaffee 22,18 A
        Zwischensumme 23,47
        SUMME EUR 23,47
        Geg. BAR EUR 50,00
        Rückgeld EUR 26,53
        A= 7,0% 21,93 1,54 23,47
        Datum: 12.05.26 Uhrzeit 17:45
        """));

    [Fact]
    public void BetragInDerNaechstenZeile() => Assert.Equal((123456L, "2026-01-07", ""), Lesen("""
        Rechnung Nr. 12345
        Datum
        7. Januar 2026
        Summe
        1.234,56 €
        """));

    [Fact]
    public void EnglischeRechnung() => Assert.Equal((100050L, "2026-02-03", "Example Software Ltd"), Lesen("""
        Invoice
        Example Software Ltd, London
        Date of issue February 3, 2026
        Date due March 3, 2026
        Subtotal €840.76
        VAT (19%) €159.74
        Total €1,000.50
        """));

    [Theory]
    [InlineData("Gesamtsumme (inkl. 19% MwSt) 59,50 EUR", 5950L)]
    [InlineData("Zu zahlen 0,00 €\nGesamtpreis 20,00 €", 2000L)]
    [InlineData("Summe MwSt 3,19\nSumme Netto 16,81\nGesamt 20,00", 2000L)]
    [InlineData("Gesamtbetrag -12,00 €", -1200L)]
    [InlineData("SUMME 12, 34", 1234L)]
    [InlineData("Brot 3,00\n17,80\nVISA 17,80", 1780L)]
    [InlineData("Brot 3,00\nMilch 2,00", null)]
    [InlineData("Total USD 20.00", null)]
    [InlineData("Gesamt am 03.01.2026", null)]
    [InlineData("Summe 19,00 %", null)]
    public void Betrag(string text, long? cent) => Assert.Equal(cent, Lesen(text).Item1);

    [Theory]
    [InlineData("12.05.2026 08:15", "2026-05-12")]
    [InlineData("2026-05-12T08:15", "2026-05-12")]
    [InlineData("03. Mrz. 2026", "2026-03-03")]
    [InlineData("Fällig am 01.06.2026\n12.05.2026", "2026-05-12")]
    [InlineData("31.02.2026", null)]
    [InlineData("12.05.2027", null)]
    [InlineData("Tel. 01.23.45.67", null)]
    public void Datum(string text, string? tag) => Assert.Equal(tag, Lesen(text).Item2);

    [Theory]
    [InlineData("Kopie\nIhr Einkauf bei BAUHAUS Köln", "BAUHAUS")]
    [InlineData("OBIWAN Spielwaren GmbH & Co. KG", "OBIWAN Spielwaren GmbH & Co. KG")]
    [InlineData("Erika Muster Hosting Nord AG", "Hosting Nord AG")]
    [InlineData("Rechnung\n123\nTestfirma", "")]
    public void Lieferant(string text, string name) => Assert.Equal(name, Lesen(text, "OBI", "Bauhaus").Item3, ignoreCase: true);

    [Fact]
    public void OhneTextKommtNichts() => Assert.True(Belegangaben.Lesen(" \n ", Heute, []).Leer);
}
