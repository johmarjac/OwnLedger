using OwnLedger.Domain.Buchen;
using OwnLedger.Domain.Stammdaten;
using OwnLedger.Domain.Steuern;

namespace OwnLedger.Domain.Tests;

public class BuchungsstapelTests
{
    private static readonly DateOnly Tag = new(2026, 3, 5);
    private static readonly Steuerzeitraum Jahr = new(2026, Voranmeldung.Keine, 0);

    private static readonly Kategorie[] Kategorien =
    [
        new(1, "Dienstleistungen", Buchungsrichtung.Einnahme, EurPosten.Betriebseinnahmen),
        new(2, "Telefon", Buchungsrichtung.Ausgabe, EurPosten.Telekommunikation),
        new(3, "Abschreibung", Buchungsrichtung.Ausgabe, EurPosten.AfaBeweglich, Steuerfall.Ohne, 0),
    ];

    private static readonly Geldkonto[] Geldkonten =
        [new(1, "Bank", Geldkontoart.Bank, "", default, Tag), new(2, "Kasse", Geldkontoart.Kasse, "", default, Tag), new(3, "Zahlungsdienst", Geldkontoart.Zahlungsdienst, "", default, Tag)];

    private static Buchungsstapel Stapel(Buchung b, Besteuerung art = Besteuerung.Regelbesteuerung, Versteuerungsart versteuerung = Versteuerungsart.Ist, Kontenplan? plan = null) =>
        Buchungsstapel.Berechnen(Jahr, plan ?? new(), [b with { Id = 1 }], Kategorien, Geldkonten, [new(new(2020, 1, 1), art, versteuerung, Voranmeldung.Keine)]);

    private static Buchung Position(Buchungsart art, long kategorie, long cent, Steuerfall fall, decimal satz, int privat = 0, long? konto = 1) =>
        new(0, art, Tag, "Test", [new(kategorie, null, new(cent), fall, satz, Steuerrechnung.Fuer(fall, new(cent), satz), privat)], konto);

    private static (long, bool, string, string, string)[] Kurz(Buchungsstapel s) => [.. s.Zeilen.Select(z => (z.Betrag.Cent, z.Soll, z.Konto, z.Gegenkonto, z.Schluessel))];

    [Theory]
    [InlineData(Steuerfall.Steuerpflichtig, 19, "8400")]
    [InlineData(Steuerfall.Steuerpflichtig, 7, "8300")]
    [InlineData(Steuerfall.Kleinunternehmer, 0, "8192")]
    [InlineData(Steuerfall.LeistungEu, 0, "8336")]
    [InlineData(Steuerfall.LieferungEu, 0, "8125")]
    public void ErloeseRichtenSichNachDemSteuerfall(Steuerfall fall, int satz, string konto) =>
        Assert.Equal([(11_900, true, "1200", konto, "")], Kurz(Stapel(Position(Buchungsart.Einnahme, 1, 11_900, fall, satz))));

    [Fact]
    public void EigenesErloeskontoBrauchtEinenSteuerschluessel() =>
        Assert.Equal([(11_900, true, "1200", "8500", "3")], Kurz(Stapel(Position(Buchungsart.Einnahme, 1, 11_900, Steuerfall.Steuerpflichtig, 19), plan: new(Kategorien: new Dictionary<long, string> { [1] = "8500" }))));

    [Fact]
    public void PrivaterAnteilGehtOhneVorsteuerAnDieEntnahme() =>
        Assert.Equal([(8_330, false, "1200", "4920", "9"), (3_570, false, "1200", "1800", "")], Kurz(Stapel(Position(Buchungsart.Ausgabe, 2, 11_900, Steuerfall.Steuerpflichtig, 19, 30))));

    [Fact]
    public void KleinunternehmerBuchenOhneSchluessel() =>
        Assert.Equal([(11_900, false, "1200", "4920", "")], Kurz(Stapel(Position(Buchungsart.Ausgabe, 2, 11_900, Steuerfall.Steuerpflichtig, 19), Besteuerung.Kleinunternehmer)));

    [Fact]
    public void ErstattungUndStornoDrehenDieSeite() =>
        Assert.Equal([(11_900, true, "1200", "4920", "9")], Kurz(Stapel(Position(Buchungsart.Ausgabe, 2, 11_900, Steuerfall.Steuerpflichtig, 19).Storno())));

    [Fact]
    public void SteuerschuldnerschaftBekommtSchluesselNurBeiVollemAbzug()
    {
        Assert.Equal([(10_000, false, "1200", "4920", "19")], Kurz(Stapel(Position(Buchungsart.Ausgabe, 2, 10_000, Steuerfall.ErwerbEu, 19))));
        var klein = Stapel(Position(Buchungsart.Ausgabe, 2, 10_000, Steuerfall.ReverseChargeEu, 19), Besteuerung.Kleinunternehmer);
        Assert.Equal([(10_000, false, "1200", "4920", "")], Kurz(klein));
        Assert.Single(klein.Hinweise);
    }

    [Fact]
    public void AndererSteuersatzUndSollVersteuerungWerdenGemeldet() =>
        Assert.Equal(2, Stapel(Position(Buchungsart.Einnahme, 1, 11_600, Steuerfall.Steuerpflichtig, 16), versteuerung: Versteuerungsart.Soll).Hinweise.Count);

    [Fact]
    public void OhneZahlungUndZwischenGeldkonten()
    {
        Assert.Equal([(5_000, false, "0400", "4830", "")], Kurz(Stapel(Position(Buchungsart.Ausgabe, 3, 5_000, Steuerfall.Ohne, 0, konto: null))));
        var umbuchung = new Buchung(0, Buchungsart.Umbuchung, Tag, "Abhebung", [new(null, null, new(5_000), Steuerfall.Ohne, 0, default)], 3, 2);
        Assert.Equal([(5_000, false, "1210", "1000", "")], Kurz(Stapel(umbuchung)));
        Assert.Equal([(5_000, false, "1210", "1800", "")], Kurz(Stapel(umbuchung with { Art = Buchungsart.Privatentnahme, GegenkontoId = null })));
    }
}
