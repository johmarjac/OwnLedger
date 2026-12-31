using OwnLedger.Domain.Buchen;
using OwnLedger.Domain.Stammdaten;
using OwnLedger.Domain.Steuern;

namespace OwnLedger.Domain.Tests;

public class BuchungTests
{
    private static readonly DateOnly Tag = new(2026, 3, 31);

    private static Buchung Ausgabe(long cent = 11900, long steuer = 1900, Steuerfall fall = Steuerfall.Steuerpflichtig, int privat = 0) =>
        new Buchung(1, Buchungsart.Ausgabe, Tag, "Test", [new(1, null, new(cent), fall, 19, new(steuer), privat)], GeldkontoId: 1);

    [Theory]
    [InlineData(11900, 19, 1900)]
    [InlineData(10700, 7, 700)]
    [InlineData(100, 19, 16)]      // 0,15966 €
    [InlineData(-11900, 19, -1900)]
    [InlineData(999, 7, 65)]       // 0,65355 €
    [InlineData(12345, 0, 0)]
    public void EnthalteneSteuer(long brutto, decimal satz, long steuer) => Assert.Equal(new(steuer), Steuerrechnung.Enthalten(new(brutto), satz));

    [Fact]
    public void ReverseChargeSteuerKommtObendrauf()
    {
        Assert.Equal(new(1900), Steuerrechnung.Fuer(Steuerfall.ReverseChargeEu, new(10000), 19));
        var p = new Position(1, null, new(10000), Steuerfall.ReverseChargeEu, 19, new(1900));
        Assert.Equal(new(10000), p.Netto);
        Assert.Equal(new(10000), Ausgabe().Positionen[0].Netto);
        Assert.Equal(Geldbetrag.Null, new Position(1, null, new(1900), Steuerfall.Einfuhrumsatzsteuer, 0, new(1900)).Netto);
    }

    [Fact]
    public void GueltigeBuchungHatKeineFehler() => Assert.Empty(Ausgabe().Pruefen());

    public static TheoryData<Buchung> Ungueltig => new()
    {
        Ausgabe() with { Text = " " },
        Ausgabe(0, 0),
        Ausgabe(steuer: 1950),
        Ausgabe(fall: Steuerfall.Kleinunternehmer, steuer: 0),
        Ausgabe(privat: 101),
        Ausgabe() with { Art = Buchungsart.Einnahme, Positionen = [new(1, null, new(100), Steuerfall.ErwerbEu, 19, new(19))] },
        Ausgabe() with { Datum = null, Belegdatum = null, GeldkontoId = null },
        Ausgabe() with { Datum = null, Belegdatum = Tag },
        Ausgabe() with { EurJahr = 2028 },
        Ausgabe() with { GegenkontoId = 2 },
        Ausgabe() with { Positionen = [new(null, null, new(100), Steuerfall.Ohne, 0, default)] },
        new Buchung(1, Buchungsart.Umbuchung, Tag, "x", [new(null, null, new(100), Steuerfall.Ohne, 0, default)], 1, 1),
        new Buchung(1, Buchungsart.Umbuchung, Tag, "x", [new(null, null, new(100), Steuerfall.Ohne, 0, default)], 1),
        new Buchung(1, Buchungsart.Privatentnahme, Tag, "x", [new(5, null, new(100), Steuerfall.Ohne, 0, default)], 1),
        new Buchung(1, Buchungsart.Privatentnahme, Tag, "x", [new(null, null, new(-100), Steuerfall.Ohne, 0, default)], 1),
    };

    [Theory, MemberData(nameof(Ungueltig))]
    public void UngueltigeBuchungenWerdenAbgelehnt(Buchung buchung) => Assert.NotEmpty(buchung.Pruefen());

    [Fact]
    public void OffeneAusgabeBrauchtNurEinBelegdatum() =>
        Assert.Empty((Ausgabe() with { Datum = null, Belegdatum = Tag, GeldkontoId = null }).Pruefen());

    [Fact]
    public void WirkungAufKontenUndStornoHebenSichAuf()
    {
        var umbuchung = new Buchung(1, Buchungsart.Umbuchung, Tag, "x", [new(null, null, new(100), Steuerfall.Ohne, 0, default)], 1, 2);
        Assert.Equal((-100, 100, 0), (umbuchung.Wirkung(1).Cent, umbuchung.Wirkung(2).Cent, umbuchung.Wirkung(3).Cent));
        foreach (var b in new[] { umbuchung, Ausgabe(), Ausgabe() with { Art = Buchungsart.Einnahme } })
        {
            var storno = b.Storno();
            Assert.Empty(storno.Pruefen());
            Assert.Equal(b.Datum, storno.Datum);
            Assert.Equal(0, b.Wirkung(1).Cent + storno.Wirkung(1).Cent);
            Assert.Equal(0, b.Positionen[0].Steuer.Cent + storno.Positionen[0].Steuer.Cent);
        }
    }

    [Fact]
    public void WiederholungBleibtAmMonatsende()
    {
        var w = new Wiederholung(1, Ausgabe(), Rhythmus.Monatlich, new(2026, 1, 31), new(2026, 5, 30), 1);
        Assert.Equal([new(2026, 2, 28), new(2026, 3, 31), new(2026, 4, 30)], w.Faellig(new(2026, 12, 31)));
        Assert.Empty(w.Faellig(new(2026, 2, 27)));
        Assert.False(w.Beendet);
        Assert.True((w with { Gebucht = 4 }).Beendet);
    }

    [Fact]
    public void SteuerstatusGiltAbSeinemTag()
    {
        Steuerstatus[] alle = [new(new(2025, 1, 1), Besteuerung.Kleinunternehmer, Versteuerungsart.Ist, Voranmeldung.Keine), new(new(2026, 7, 1), Besteuerung.Regelbesteuerung, Versteuerungsart.Ist, Voranmeldung.Monatlich)];
        Assert.Null(Steuerstatus.Am(alle, new(2024, 12, 31)));
        Assert.Equal(Besteuerung.Kleinunternehmer, Steuerstatus.Am(alle, new(2026, 6, 30))!.Besteuerung);
        Assert.Equal(Besteuerung.Regelbesteuerung, Steuerstatus.Am(alle, new(2026, 7, 1))!.Besteuerung);
    }

    [Theory]
    [InlineData("DE89 3704 0044 0532 0130 00", true)]
    [InlineData("DE89370400440532013001", false)]
    [InlineData("DE8937040044053201300", false)]
    [InlineData("GB29NWBK60161331926819", true)]
    [InlineData("", false)]
    public void Iban(string iban, bool gueltig) => Assert.Equal(gueltig, Pruefziffern.IbanGueltig(iban));

    [Theory]
    [InlineData("DE136695976", true)]
    [InlineData("DE136695977", false)]
    [InlineData("ATU12345678", true)]
    [InlineData("136695976", false)]
    [InlineData("XX123456789", false)]
    public void UstId(string id, bool gueltig) => Assert.Equal(gueltig, Pruefziffern.UstIdGueltig(id));
}
