using Buchhaltung.Domain;

namespace Buchhaltung.Domain.Tests;

public class GeldbetragTests
{
    [Theory]
    [InlineData("0.005", 1)]
    [InlineData("-0.005", -1)]
    [InlineData("0.0049", 0)]
    [InlineData("19.99", 1999)]
    public void RundetKaufmaennisch(string euro, long cent) =>
        Assert.Equal(cent, Geldbetrag.AusEuro(decimal.Parse(euro, System.Globalization.CultureInfo.InvariantCulture)).Cent);

    [Fact]
    public void RechnetInCent()
    {
        Assert.Equal(new Geldbetrag(30), new Geldbetrag(10) + new Geldbetrag(20));
        Assert.Equal(new Geldbetrag(-10), new Geldbetrag(10) - new Geldbetrag(20));
        Assert.Equal(new Geldbetrag(-10), -new Geldbetrag(10));
        Assert.Equal(12.34m, new Geldbetrag(1234).Euro);
    }

    [Fact]
    public void UeberlaufWirdGemeldet() => Assert.Throws<OverflowException>(() => new Geldbetrag(long.MaxValue) + new Geldbetrag(1));
}
