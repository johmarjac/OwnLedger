using Buchhaltung.Application;

namespace Buchhaltung.Storage.Tests;

public sealed class GeraeteEinstellungenTests : IDisposable
{
    private readonly Datenordner _ordner = new(Directory.CreateTempSubdirectory("buchhaltung").FullName);

    public void Dispose() => Directory.Delete(_ordner.Pfad, true);

    [Fact]
    public void WerteUeberstehenDenNeustart()
    {
        var erste = new GeraeteEinstellungen(_ordner);
        Assert.Null(erste.Lesen("design"));
        erste.Schreiben("design", "Hell");
        erste.Schreiben("design", "Dunkel");
        Assert.Equal("Dunkel", new GeraeteEinstellungen(_ordner).Lesen("design"));
    }

    [Fact]
    public void KaputteDateiVerhindertDenStartNicht()
    {
        File.WriteAllText(Path.Combine(_ordner.Pfad, "geraet.json"), "{ kaputt");
        var einstellungen = new GeraeteEinstellungen(_ordner);
        Assert.Null(einstellungen.Lesen("design"));
        einstellungen.Schreiben("design", "Hell");
        Assert.Equal("Hell", new GeraeteEinstellungen(_ordner).Lesen("design"));
    }
}
