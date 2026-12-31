using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Buchhaltung.Application;
using Buchhaltung.Infrastructure;
using Buchhaltung.Presentation;
using Buchhaltung.Presentation.Tests;
using Buchhaltung.Security;
using Buchhaltung.Storage;
using Microsoft.Extensions.DependencyInjection;

[assembly: AvaloniaTestApplication(typeof(Testaufbau))]

namespace Buchhaltung.Presentation.Tests;

public static class Testaufbau
{
    public static ServiceProvider Verdrahten(params ISeite[] weitere)
    {
        var dienste = new ServiceCollection();
        dienste.AddSingleton(new Datenordner(Directory.CreateTempSubdirectory("buchhaltung").FullName));
        dienste.AddApplication().AddInfrastructure().AddSecurity().AddStorage().AddPresentation();
        foreach (var seite in weitere) dienste.AddSingleton(seite);
        if (weitere.Length > 0) dienste.AddSingleton<IModul>(new TestModul());
        return dienste.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure(() => new App(Verdrahten())).UseSkia().WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    private sealed class TestModul : IModul
    {
        public string Id => "test";
        public string Name => "Test";
        public bool IstKern => false;
    }
}

public class OberflaecheTests
{
    private sealed class TestSeite : ISeite
    {
        public string Titel => "Testseite";
        public string Symbol => "M0 0h24v24H0z";
        public int Reihenfolge => 1;
        public string? ModulId => "test";
    }

    [AvaloniaTheory]
    [InlineData(1100, 750, Design.Hell)]
    [InlineData(1100, 750, Design.Dunkel)]
    [InlineData(390, 800, Design.Hell)]
    [InlineData(390, 800, Design.Dunkel)]
    public void StartetLeerInBeidenDesignsUndGroessen(int breite, int hoehe, Design design)
    {
        using var dienste = Testaufbau.Verdrahten();
        dienste.GetRequiredService<Designwahl>().Aktuell = design;
        var fenster = Zeigen(dienste, breite, hoehe, out var ansicht);
        Assert.Equal(design == Design.Dunkel ? ThemeVariant.Dark : ThemeVariant.Light, Avalonia.Application.Current!.ActualThemeVariant);
        Assert.Contains(ansicht.GetVisualDescendants().OfType<TextBlock>(), t => t.Classes.Contains("seite") && t.Text == "Einstellungen");
        Assert.Equal(breite < 700, ansicht.Classes.Contains("schmal"));
        if (Environment.GetEnvironmentVariable("BILDER") is { } ziel)
            fenster.CaptureRenderedFrame()!.Save(Path.Combine(ziel, $"geruest-{breite}-{design}.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        fenster.Close();
    }

    [AvaloniaFact]
    public void AbgeschaltetesModulVerschwindetAusDerNavigation()
    {
        using var dienste = Testaufbau.Verdrahten(new TestSeite());
        var modell = dienste.GetRequiredService<HauptModell>();
        Assert.Equal(["Testseite", "Einstellungen"], modell.Seiten.Select(s => s.Titel));
        Assert.Equal("Testseite", modell.Aktuell!.Titel);
        dienste.GetRequiredService<Modulverwaltung>().Schalten("test", false);
        Assert.Equal("Einstellungen", Assert.Single(modell.Seiten).Titel);
        Assert.Equal("Einstellungen", modell.Aktuell!.Titel);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReiterBleibtGewaehltWennDieTastaturOffenIst(bool tastaturOffen)
    {
        using var dienste = Testaufbau.Verdrahten(new TestSeite());
        var ansicht = new HauptAnsicht { DataContext = dienste.GetRequiredService<HauptModell>() };
        ansicht.Classes.Set("schmal", true);
        ansicht.Classes.Set("tippt", tastaturOffen);
        var fenster = new Window { Width = 390, Height = 800, Content = ansicht };
        fenster.Show();
        Zeichnen(fenster);
        Assert.Equal(0, ansicht.FindControl<TabControl>("Reiter")!.SelectedIndex);
        fenster.Close();
    }

    [AvaloniaFact]
    public void AnsichtLaesstSichAbhaengenUndWiederEinsetzen()
    {
        using var dienste = Testaufbau.Verdrahten();
        var ansicht = new HauptAnsicht { DataContext = dienste.GetRequiredService<HauptModell>() };
        var fenster = new Window { Width = 390, Height = 800, Content = ansicht };
        fenster.Show();
        fenster.Content = null;
        fenster.Content = ansicht;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("schmal", ansicht.Classes);
        fenster.Close();
    }

    [Fact]
    public void LeistenBleibenFreiAuchNachDerTastatur()
    {
        var leisten = new Thickness(0, 48, 0, 24);
        Assert.Equal(new Thickness(0, 48, 0, 24), HauptAnsicht.Raender(leisten, 0));
        Assert.Equal(new Thickness(0, 48, 0, 320), HauptAnsicht.Raender(leisten, 320));
    }

    private static Window Zeigen(IServiceProvider dienste, int breite, int hoehe, out HauptAnsicht ansicht)
    {
        ansicht = new HauptAnsicht { DataContext = dienste.GetRequiredService<HauptModell>() };
        var fenster = new Window { Width = breite, Height = hoehe, Content = ansicht };
        fenster.Show();
        Zeichnen(fenster);
        return fenster;
    }

    private static void Zeichnen(Window fenster)
    {
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            fenster.CaptureRenderedFrame()?.Dispose();
        }
    }
}
