using OwnLedger.Domain.Steuern;

namespace OwnLedger.Domain.Tests;

/// <summary>Beispielfälle zu §§ 6 und 7 EStG, von Hand gerechnet.</summary>
public class AnlageTests
{
    private static DateOnly T(int jahr, int monat, int tag = 1) => new(jahr, monat, tag);
    private static Anlage A(Abschreibungsart methode, DateOnly am, decimal kosten, int jahre = 0, decimal prozent = 0) => new(1, "x", Anlagenart.Beweglich, methode, am, Geldbetrag.AusEuro(kosten), jahre, prozent);
    private static decimal[] Afa(Anlage a, int bis = 2100) => [.. a.Plan(bis).Select(p => p.Abschreibung.Euro)];

    [Fact]
    public void LinearAbDemMonatDerAnschaffung()
    {
        // 3.600 € über 3 Jahre, gekauft im April: 9 Zwölftel im ersten Jahr, 3 im letzten.
        Assert.Equal([900m, 1200m, 1200m, 300m], Afa(A(Abschreibungsart.Linear, T(2026, 4, 30), 3600, 3)));
        Assert.Equal([1200m, 1200m, 1200m], Afa(A(Abschreibungsart.Linear, T(2026, 1, 31), 3600, 3)));
        // Rundung: Die Summe trifft immer genau die Kosten.
        Assert.Equal([333.33m, 333.34m, 333.33m], Afa(A(Abschreibungsart.Linear, T(2026, 1), 1000, 3)));
    }

    [Fact]
    public void DegressivMitUebergangZurLinearen()
    {
        // 10.000 €, 10 Jahre, 30 %, voller Satz ab Januar. Ab dem achten Jahr ist der Rest gleichmäßig verteilt günstiger: 823,54 / 3 > 823,54 * 30 %.
        Assert.Equal([3000m, 2100m, 1470m, 1029m, 720.30m, 504.21m, 352.95m, 274.51m, 274.52m, 274.51m], Afa(A(Abschreibungsart.Degressiv, T(2026, 1), 10_000, 10, 30)));
        // Im Juli gekauft: halber Satz im ersten Jahr, danach vom Restwert.
        Assert.Equal([1500m, 2550m], Afa(A(Abschreibungsart.Degressiv, T(2026, 7), 10_000, 10, 30), 2027));
    }

    [Theory]
    [InlineData(2025, 6, 30, 10, 30, false)]
    [InlineData(2025, 7, 1, 10, 30, true)]
    [InlineData(2027, 12, 31, 10, 30, true)]
    [InlineData(2028, 1, 1, 10, 30, false)]
    [InlineData(2026, 1, 1, 10, 30.01, false)]
    [InlineData(2026, 1, 1, 20, 15, true)]
    [InlineData(2026, 1, 1, 20, 15.01, false)]
    public void GrenzenDerDegressivenAbschreibung(int jahr, int monat, int tag, int dauer, double satz, bool erlaubt) =>
        Assert.Equal(erlaubt, A(Abschreibungsart.Degressiv, T(jahr, monat, tag), 10_000, dauer, (decimal)satz).Pruefen().Count == 0);

    [Fact]
    public void SammelpostenLaeuftFuenfJahreAuchNachAbgang()
    {
        var a = A(Abschreibungsart.Sammelposten, T(2026, 11), 999.99m);
        Assert.Equal([200m, 200m, 199.99m, 200m, 200m], Afa(a));
        Assert.Equal(Afa(a), Afa(a with { AbgangAm = T(2027, 3) }));
        Assert.Empty(a.Pruefen());
        Assert.NotEmpty((a with { Kosten = new(25_000) }).Pruefen());
        Assert.NotEmpty((a with { Kosten = new(100_001) }).Pruefen());
    }

    [Fact]
    public void AbgangSchreibtBisZumMonatAbUndDenRestAus()
    {
        var a = A(Abschreibungsart.Linear, T(2026, 1), 3600, 3) with { AbgangAm = T(2027, 6, 15) };
        var letztes = a.Plan(2100)[^1];
        Assert.Equal((2027, 600m, 1800m, 0m), (letztes.Jahr, letztes.Abschreibung.Euro, letztes.Restbuchwert.Euro, letztes.Buchwert.Euro));
        var grund = new Anlage(1, "Acker", Anlagenart.Unbeweglich, Abschreibungsart.Keine, T(2026, 1), new(5_000_000)) with { AbgangAm = T(2028, 1) };
        Assert.Equal([0m, 0m, 0m], Afa(grund));
        Assert.Equal((50_000m, 50_000m), (grund.Buchwert(2027).Euro, grund.Plan(2100)[^1].Restbuchwert.Euro));
        // Im selben Jahr gekauft und verkauft.
        var kurz = A(Abschreibungsart.Linear, T(2026, 3), 1200, 1) with { AbgangAm = T(2026, 5) };
        Assert.Equal((300m, 900m), (kurz.Plan(2100)[0].Abschreibung.Euro, kurz.Plan(2100)[0].Restbuchwert.Euro));
    }

    [Fact]
    public void UebernahmeSetztDenBisherigenPlanFort()
    {
        var a = A(Abschreibungsart.Linear, T(2024, 7), 3600, 3) with { UebernommenBis = 2025, Abgeschrieben = new(180_000) };
        Assert.Equal([(2026, 1200m), (2027, 600m)], a.Plan(2100).Select(p => (p.Jahr, p.Abschreibung.Euro)));
        Assert.Equal((1800m, 600m, 0m, 0m), (a.Buchwert(2025).Euro, a.Buchwert(2026).Euro, a.Buchwert(2027).Euro, a.Buchwert(2023).Euro));
        Assert.Empty((A(Abschreibungsart.Degressiv, T(2022, 1), 1000, 8, 25) with { UebernommenBis = 2025, Abgeschrieben = new(70_000) }).Pruefen());
    }

    [Fact]
    public void ComputerSofort() => Assert.Equal([1500m], Afa(A(Abschreibungsart.Sofort, T(2026, 12, 31), 1500)));

    [Fact]
    public void JederPlanVerteiltGenauDieKosten()
    {
        foreach (var methode in new[] { Abschreibungsart.Linear, Abschreibungsart.Degressiv })
            for (var jahre = 1; jahre <= 25; jahre++)
                for (var monat = 1; monat <= 12; monat++)
                {
                    var plan = A(methode, T(2026, monat), 12_345.67m, jahre, Anlage.HoechstsatzDegressiv(jahre)).Plan(2100);
                    Assert.Equal(12_345.67m, plan.Sum(p => p.Abschreibung.Euro));
                    Assert.All(plan, p => Assert.True(p.Abschreibung.Cent > 0));
                    Assert.Equal(monat == 1 ? jahre : jahre + 1, plan.Count);
                }
    }
}
