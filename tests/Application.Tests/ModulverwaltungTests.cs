using Buchhaltung.Application;

namespace Buchhaltung.Application.Tests;

public class ModulverwaltungTests
{
    private sealed record TestModul(string Id, bool IstKern = false) : IModul
    {
        public string Name => Id;
    }

    [Fact]
    public void ModulLaesstSichAusUndEinschalten()
    {
        var verwaltung = new Modulverwaltung([new TestModul("rechnungen"), new TestModul("projekte")]);
        var meldungen = 0;
        verwaltung.Geaendert += (_, _) => meldungen++;
        verwaltung.Schalten("projekte", false);
        verwaltung.Schalten("projekte", false);
        Assert.False(verwaltung.IstAktiv("projekte"));
        Assert.Equal("rechnungen", Assert.Single(verwaltung.Aktive).Id);
        verwaltung.Schalten("projekte", true);
        Assert.True(verwaltung.IstAktiv("projekte"));
        Assert.Equal(2, meldungen);
    }

    [Fact]
    public void KernmodulBleibtAktiv()
    {
        var verwaltung = new Modulverwaltung([new TestModul("buchungen", IstKern: true)]);
        Assert.Throws<InvalidOperationException>(() => verwaltung.Schalten("buchungen", false));
        Assert.True(verwaltung.IstAktiv("buchungen"));
    }

    [Fact]
    public void UnbekannteUndDoppelteKennungenWerdenAbgelehnt()
    {
        Assert.Throws<InvalidOperationException>(() => new Modulverwaltung([new TestModul("a"), new TestModul("a")]));
        Assert.Throws<ArgumentException>(() => new Modulverwaltung([]).Schalten("a", true));
        Assert.False(new Modulverwaltung([]).IstAktiv("a"));
    }
}
