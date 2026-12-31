using System.Security.Cryptography;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Microsoft.Data.Sqlite;
using Prototyp;
using Prototyp.Ansicht;
using Prototyp.Dienste;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(Testaufbau))]

public static class Testaufbau
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

public sealed class TestGeraet : IGeraet, IDisposable
{
    private byte[]? _abgelegt;
    public string Name => "Test";
    public string Datenordner { get; } = Directory.CreateTempSubdirectory("prototyp").FullName;
    public bool HatKamera => true;
    public byte[]? Foto { get; init; }
    public Task<byte[]?> FotoAufnehmenAsync() => Task.FromResult(Foto);
    public Task<string?> BiometrieHindernisAsync() => Task.FromResult<string?>(null);
    public Task SchluesselHinterlegenAsync(byte[] s) { _abgelegt = s; return Task.CompletedTask; }
    public Task<byte[]> SchluesselEntsperrenAsync() => Task.FromResult(_abgelegt!.ToArray());
    public void Dispose() => Directory.Delete(Datenordner, true);
}

public class GeldTests
{
    [Theory]
    [InlineData("1.234,56", 123456)] [InlineData("12,5", 1250)] [InlineData("12.50", 1250)] [InlineData("12.5", 1250)]
    [InlineData("1.234", 123400)] [InlineData("-3,00 €", -300)] [InlineData("0,01", 1)] [InlineData("1234567,89", 123456789)]
    public void Liest(string text, long cent) { Assert.True(Geld.Lesen(text, out var c)); Assert.Equal(cent, c); }

    [Theory]
    [InlineData("")] [InlineData(null)] [InlineData("abc")] [InlineData("1,234")] [InlineData("1.23.4")] [InlineData("1,2,3")] [InlineData("99999999999999999999")]
    public void LehntAb(string? text) => Assert.False(Geld.Lesen(text, out _));
}

public class TresorTests
{
    [Fact]
    public void DatenbankIstVerschluesseltUndErkenntManipulation()
    {
        using var g = new TestGeraet();
        var pfad = Path.Combine(g.Datenordner, "t.dbx");
        var key = RandomNumberGenerator.GetBytes(32);
        new Datenbank(pfad, key).TestdatenAnlegen(5000);
        var liste = new Datenbank(pfad, key).Alle();
        Assert.Equal(5000, liste.Count);
        Pruefungen.KeinKlartext(pfad);
        Pruefungen.FalscherSchluessel(pfad);
        var b = File.ReadAllBytes(pfad);
        b[b.Length / 2] ^= 1;
        File.WriteAllBytes(pfad, b);
        Assert.Throws<SqliteException>(() => new Datenbank(pfad, key).Alle());
    }

    [Fact]
    public void BelegErkenntManipulation()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var c = Krypto.Verschluesseln([1, 2, 3], key);
        Assert.Equal([1, 2, 3], Krypto.Entschluesseln(c, key));
        c[^1] ^= 1;
        Assert.Throws<CryptographicException>(() => Krypto.Entschluesseln(c, key));
    }
}

public class AblaufTests
{
    private static async Task<HauptModell> Offen(TestGeraet g)
    {
        var m = new HauptModell(g) { Passwort = "geheim" };
        await m.TresorAnlegenCommand.ExecuteAsync(null);
        Assert.True(m.Offen);
        return m;
    }

    [AvaloniaFact]
    public async Task AnlegenSperrenOeffnenBiometrieFormular()
    {
        using var g = new TestGeraet();
        var m = await Offen(g);
        await m.BiometrieEinrichtenCommand.ExecuteAsync(null);
        m.SperrenCommand.Execute(null);
        Assert.False(m.Offen);
        Assert.Empty(m.Buchungen);
        Assert.False(m.SpeichernCommand.CanExecute(null));
        await m.BiometrieOeffnenCommand.ExecuteAsync(null);
        Assert.True(m.Offen);
        m.SperrenCommand.Execute(null);
        Assert.All(m.Ergebnisse, e => Assert.True(e.Ok, e.Detail));

        m.Passwort = "falsch";
        await m.TresorOeffnenCommand.ExecuteAsync(null);
        Assert.False(m.Offen);
        m.Passwort = "geheim";
        await m.TresorOeffnenCommand.ExecuteAsync(null);
        Assert.True(m.Offen);

        (m.Betrag, m.Beschreibung) = ("12,50", "Bleistifte");
        await m.SpeichernCommand.ExecuteAsync(null);
        m.Suche = "bleistift";
        Assert.Equal(1250, Assert.Single(m.Buchungen).Cent);
    }

    [AvaloniaFact]
    public async Task FotoKommtBitgenauZurueck()
    {
        using var bild = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(1200, 900));
        using var s = new MemoryStream();
        bild.Save(s, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        using var g = new TestGeraet { Foto = s.ToArray() };
        var m = new HauptModell(g);
        await m.FotoAufnehmenCommand.ExecuteAsync(null);
        var e = Assert.Single(m.Ergebnisse);
        Assert.True(e.Ok, e.Detail);
        Assert.Contains("1200 x 900", e.Detail);
        Assert.NotNull(m.Foto);
    }

    [AvaloniaTheory]
    [InlineData(1100, 750, "breit", "Hell")]
    [InlineData(1100, 750, "breit", "Dunkel")]
    [InlineData(390, 800, "schmal", "Hell")]
    [InlineData(390, 800, "schmal", "Dunkel")]
    public async Task AnsichtPasstSichAn(int breite, int hoehe, string name, string design)
    {
        using var g = new TestGeraet();
        var m = await Offen(g);
        m.Design = design;
        Assert.Equal(design, new HauptModell(g).Design);
        Assert.Equal(design == "Dunkel" ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light, Application.Current!.ActualThemeVariant);
        var ansicht = new HauptAnsicht { DataContext = m };
        var fenster = new Window { Width = breite, Height = hoehe, Content = ansicht };
        fenster.Show();
        var reiter = ansicht.FindControl<TabControl>("Reiter")!;
        var ziel = Environment.GetEnvironmentVariable("BILDER");
        for (var i = 0; i < reiter.ItemCount; i++)
        {
            reiter.SelectedIndex = i;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            using var b = fenster.CaptureRenderedFrame();
            Assert.NotNull(b);
            if (ziel is not null) b!.Save(Path.Combine(ziel, $"{name}-{design}-{i}.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
        Assert.Equal(name == "breit", ansicht.FindControl<DataGrid>("Tabelle")!.IsVisible);
        Assert.Equal(name == "schmal", ansicht.FindControl<ListBox>("Liste")!.IsVisible);
        fenster.Close();
    }

    [AvaloniaFact]
    public void OffeneTastaturBlendetNurDieNavigationAus()
    {
        using var g = new TestGeraet();
        var ansicht = new HauptAnsicht { DataContext = new HauptModell(g) };
        var fenster = new Window { Width = 390, Height = 800, Content = ansicht };
        fenster.Show();
        var reiter = ansicht.FindControl<TabControl>("Reiter")!;
        reiter.SelectedIndex = 2;
        void Zeichnen() { Avalonia.Threading.Dispatcher.UIThread.RunJobs(); fenster.CaptureRenderedFrame()?.Dispose(); }
        Zeichnen();
        Assert.True(((TabItem)reiter.Items[0]!).IsEffectivelyVisible);
        ansicht.Classes.Set("tippt", true);
        Zeichnen();
        Assert.Equal(2, reiter.SelectedIndex);
        Assert.False(((TabItem)reiter.Items[0]!).IsEffectivelyVisible);
        ansicht.Classes.Set("tippt", false);
        Zeichnen();
        Assert.Equal(2, reiter.SelectedIndex);
        Assert.True(((TabItem)reiter.Items[0]!).IsEffectivelyVisible);
        fenster.Close();
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void NachDemStartIstEinReiterGewaehlt(bool tastaturOffen)
    {
        using var g = new TestGeraet();
        var ansicht = new HauptAnsicht { DataContext = new HauptModell(g) };
        ansicht.Classes.Set("schmal", true);
        ansicht.Classes.Set("tippt", tastaturOffen);
        var fenster = new Window { Width = 390, Height = 800, Content = ansicht };
        fenster.Show();
        for (var i = 0; i < 3; i++) { Avalonia.Threading.Dispatcher.UIThread.RunJobs(); fenster.CaptureRenderedFrame()?.Dispose(); }
        Assert.Equal(0, ansicht.FindControl<TabControl>("Reiter")!.SelectedIndex);
        fenster.Close();
    }

    [AvaloniaFact]
    public void AnsichtLaesstSichAbhaengenUndWiederEinsetzen()
    {
        var g = new TestGeraet();
        var ansicht = new HauptAnsicht { DataContext = new HauptModell(g) };
        var fenster = new Window { Width = 390, Height = 800, Content = ansicht };
        fenster.Show();
        fenster.Content = null;
        fenster.Content = ansicht;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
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
}
