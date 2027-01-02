using Avalonia.Headless.XUnit;
using Microsoft.Extensions.DependencyInjection;
using OwnLedger.Application;
using OwnLedger.Presentation.Einstellungen;
using OwnLedger.Presentation.Grundlage;

namespace OwnLedger.Presentation.Tests;

public partial class OberflaecheTests
{
    private sealed class TestUpdates : IUpdates
    {
        public int Gesucht { get; private set; }
        public Update? Neu { get; set; } = new(new(99, 0, 0), 30_000_000, new("https://example.org/a"), new("https://example.org/b"), new("https://example.org/c"));
        public bool Offline { get; set; }
        public bool Moeglich => true;
        public Task<Update?> Suchen(Version jetzige, CancellationToken abbruch = default) { Gesucht++; return Offline ? throw new HttpRequestException() : Task.FromResult(Neu); }
        public Task<string> Laden(Update update, CancellationToken abbruch = default, OwnLedger.Application.Tresor.Uebertragung? uebertragung = null) => Task.FromResult("datei");
        public void Aufraeumen() { }
    }

    private sealed class Updategeraet(bool beimBeenden) : IGeraet
    {
        private readonly EinfachesGeraet _sonst = new();
        public List<(string, bool)> Installiert { get; } = [];
        public bool Erlaubt { get; set; } = true;
        public string? Updateart => "x";
        public bool UpdateBeimBeenden => beimBeenden;
        public Task<bool> UpdateErlauben() => Task.FromResult(Erlaubt);
        public Task UpdateInstallieren(string datei, bool neuStarten) { Installiert.Add((datei, neuStarten)); return Task.CompletedTask; }
        public string Name => "Test";
        public Task<string?> BiometrieHindernis() => _sonst.BiometrieHindernis();
        public bool HatSchluessel(Guid tresor) => false;
        public Task SchluesselHinterlegen(Guid tresor, byte[] schluessel) => Task.CompletedTask;
        public Task<byte[]?> SchluesselHolen(Guid tresor) => _sonst.SchluesselHolen(tresor);
        public void SchluesselVergessen(Guid tresor) { }
        public bool HatKamera => false;
        public Task<byte[]?> FotoAufnehmen() => _sonst.FotoAufnehmen();
        public Task<IReadOnlyList<byte[]>?> PdfAnzeigen(byte[] pdf, int hoechstensSeiten) => _sonst.PdfAnzeigen(pdf, hoechstensSeiten);
        public bool ErkenntText => false;
        public Task<string?> TextErkennen(byte[] bild) => _sonst.TextErkennen(bild);
    }

    [AvaloniaFact]
    public async Task UpdateUnterWindowsBeimBeenden()
    {
        var (updates, geraet, uhr) = (new TestUpdates { Neu = null }, new Updategeraet(true), new Testuhr());
        using var dienste = Testaufbau.Verdrahten(d => d.AddSingleton<IUpdates>(updates).AddSingleton<IGeraet>(geraet).AddSingleton<TimeProvider>(uhr));
        dienste.GetRequiredService<WurzelModell>();
        await Einrichten(dienste);
        var steuerung = dienste.GetRequiredService<Updatesteuerung>();
        await steuerung.Beginnen();
        // Schon beim Entsperren gesucht, am selben Tag nicht noch einmal.
        Assert.Equal(1, updates.Gesucht);
        uhr.Jetzt = uhr.Jetzt.AddDays(1);
        updates.Offline = true;
        await steuerung.Beginnen();
        Assert.Equal(2, updates.Gesucht);
        Assert.Null(dienste.GetRequiredService<Dialogmodell>().Meldung);
        (updates.Offline, updates.Neu) = (false, new TestUpdates().Neu);
        steuerung.BeimBeenden();
        Assert.Empty(geraet.Installiert);

        uhr.Jetzt = uhr.Jetzt.AddDays(1);
        await steuerung.Beginnen();
        Assert.Contains("beim Beenden installiert", steuerung.Status);
        Assert.Empty(geraet.Installiert);
        steuerung.BeimBeenden();
        Assert.Equal(("datei", false), Assert.Single(geraet.Installiert));

        steuerung.Automatisch = false;
        uhr.Jetzt = uhr.Jetzt.AddDays(1);
        await steuerung.Beginnen();
        Assert.Equal(3, updates.Gesucht);
    }

    [AvaloniaFact]
    public async Task UpdateAufAndroidErstNachZustimmungUndGesperrt()
    {
        var (updates, geraet) = (new TestUpdates { Neu = null }, new Updategeraet(false) { Erlaubt = false });
        using var dienste = Testaufbau.Verdrahten(d => d.AddSingleton<IUpdates>(updates).AddSingleton<IGeraet>(geraet));
        var (wurzel, dialog) = (dienste.GetRequiredService<WurzelModell>(), dienste.GetRequiredService<Dialogmodell>());
        await Einrichten(dienste);
        var steuerung = dienste.GetRequiredService<Updatesteuerung>();
        dienste.GetRequiredService<IGeraeteEinstellungen>().Schreiben("updates.zuletzt", "");
        updates.Neu = new TestUpdates().Neu;
        var lauf = steuerung.Beginnen();
        Assert.Contains("99.0.0", dialog.Titel);
        dialog.Antworten[1].Befehl.Execute(null);
        await lauf;
        Assert.Empty(geraet.Installiert);

        // Später aus den Einstellungen, zuerst ohne Erlaubnis des Systems.
        await Assert.ThrowsAsync<FachlicherFehler>(steuerung.Installieren);
        Assert.True(wurzel.Offen);
        geraet.Erlaubt = true;
        var beendet = false;
        steuerung.Beenden = () => beendet = true;
        await steuerung.Installieren();
        Assert.False(wurzel.Offen);
        Assert.Equal(("datei", true), Assert.Single(geraet.Installiert));
        Assert.True(beendet);
    }
}
