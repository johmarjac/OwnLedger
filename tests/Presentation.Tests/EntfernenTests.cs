using Avalonia.Headless.XUnit;
using Microsoft.Extensions.DependencyInjection;
using OwnLedger.Application;
using OwnLedger.Application.Tresor;
using OwnLedger.Presentation.Grundlage;
using OwnLedger.Presentation.Sperre;
using OwnLedger.Storage;

namespace OwnLedger.Presentation.Tests;

public class EntfernenTests
{
    private const string Passwort = "Testpasswort 1";

    private sealed class Fenster : IFensterdienst
    {
        public MemoryStream? Export { get; private set; }
        public bool Abbrechen { get; set; }
        public Task<IReadOnlyList<GewaehlteDatei>> DateienOeffnen(string titel, bool mehrere, params string[] endungen) => Task.FromResult<IReadOnlyList<GewaehlteDatei>>([]);
        public Task<Stream?> DateiOeffnen(string titel, params string[] endungen) => Task.FromResult<Stream?>(Export is null ? null : new MemoryStream(Export.ToArray()));
        public async Task<bool> DateiSpeichern(string titel, string vorschlag, Func<Stream, Task> schreiben)
        {
            if (Abbrechen) return false;
            await schreiben(Export = new());
            return true;
        }
        public Task<string?> OrdnerWaehlen(string titel) => Task.FromResult<string?>(null);
        public Task Kopieren(string text) => Task.CompletedTask;
    }

    private sealed record Aufbau(ServiceProvider Dienste, Fenster Fenster, string Ordner) : IDisposable
    {
        public SperrModell Sperre => Dienste.GetRequiredService<SperrModell>();
        public ITresordienst Tresor => Dienste.GetRequiredService<ITresordienst>();
        public Dialogmodell Dialog => Dienste.GetRequiredService<Dialogmodell>();
        public void Dispose() { Dienste.Dispose(); if (Directory.Exists(Ordner)) Directory.Delete(Ordner, true); }
    }

    private static async Task<Aufbau> Gesperrt(bool verbunden)
    {
        var fenster = new Fenster();
        var aufbau = new Aufbau(Testaufbau.Verdrahten(d => d.AddSingleton<IFensterdienst>(fenster)), fenster, Directory.CreateTempSubdirectory("ownledger").FullName);
        await aufbau.Tresor.Anlegen("Firma", Passwort);
        if (verbunden) await aufbau.Tresor.SpeicherortSetzen(aufbau.Ordner);
        await aufbau.Tresor.Sperren();
        aufbau.Sperre.Neu();
        return aufbau;
    }

    /// <summary>Beantwortet die Dialoge der Reihe nach, null bricht ab. Liefert ihre Titel. Fortschrittsdialoge zählen nicht.</summary>
    private static async Task<List<string>> Entfernen(Aufbau a, string passwort, params int?[] antworten)
    {
        var (titel, offen) = (new List<string>(), new Queue<int?>(antworten));
        var laeuft = a.Sperre.EntfernenCommand.ExecuteAsync(null);
        for (var i = 0; i < 1000 && !laeuft.IsCompleted; i++)
        {
            if (a.Dialog is { Offen: true, Antworten.Count: > 0 } d)
            {
                titel.Add(d.Titel);
                if (d.MitPasswort) d.Eingabe = passwort;
                if (!offen.TryDequeue(out var wahl)) Assert.Fail("Unerwarteter Dialog: " + d.Titel);
                if (wahl is { } nr) d.Antworten[nr].Befehl.Execute(null);
                else d.Zurueck();
            }
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        Assert.True(laeuft.IsCompleted);
        Assert.Empty(offen);
        Assert.Equal(Tresorzustand.Gesperrt, a.Tresor.Zustand);
        return titel;
    }

    [AvaloniaFact]
    public async Task SynchronisierterTresorVerschwindetNurVomGeraet()
    {
        using var a = await Gesperrt(verbunden: true);
        var titel = await Entfernen(a, Passwort, 0, 0);
        Assert.Equal("Vom Gerät entfernen?", titel[^1]);
        Assert.Empty(a.Tresor.Vorhandene());
        Assert.True(a.Sperre.IstWillkommen);
        await a.Tresor.VomSpeicherortHolen(a.Ordner);
        await a.Tresor.Oeffnen(a.Tresor.Vorhandene().Single().Id, Passwort);
    }

    [AvaloniaFact]
    public async Task FalschesPasswortEntferntNichts()
    {
        using var a = await Gesperrt(verbunden: true);
        await Entfernen(a, "ganz falsch!", 0);
        Assert.NotNull(a.Sperre.Fehler);
        Assert.Single(a.Tresor.Vorhandene());
    }

    [AvaloniaFact]
    public async Task OhneSpeicherortWarntErUndExportiertZuerst()
    {
        using var a = await Gesperrt(verbunden: false);
        Assert.Equal("Daten gehen verloren", (await Entfernen(a, Passwort, 0, null))[^1]);
        Assert.Single(a.Tresor.Vorhandene());

        // Abgebrochenes Speichern entfernt nichts.
        a.Fenster.Abbrechen = true;
        await Entfernen(a, Passwort, 0, 0);
        Assert.Single(a.Tresor.Vorhandene());
        a.Fenster.Abbrechen = false;

        Assert.Equal("Jetzt entfernen?", (await Entfernen(a, Passwort, 0, 0, 0))[^1]);
        Assert.Empty(a.Tresor.Vorhandene());
        await a.Sperre.AusDateiCommand.ExecuteAsync(null);
        await a.Tresor.Oeffnen(a.Tresor.Vorhandene().Single().Id, Passwort);
    }

    [AvaloniaFact]
    public async Task OhneExportFragtErEinZweitesMal()
    {
        using var a = await Gesperrt(verbunden: false);
        Assert.Equal("Wirklich ohne Export?", (await Entfernen(a, Passwort, 0, 1, null))[^1]);
        Assert.Single(a.Tresor.Vorhandene());
        await Entfernen(a, Passwort, 0, 1, 0);
        Assert.Empty(a.Tresor.Vorhandene());
        Assert.Null(a.Fenster.Export);
    }

    [AvaloniaFact]
    public async Task FehlenderSpeicherortWarnt()
    {
        using var a = await Gesperrt(verbunden: true);
        Directory.Delete(a.Ordner, true);
        Assert.Equal("Daten gehen verloren", (await Entfernen(a, Passwort, 0, null))[^1]);
        Assert.Single(a.Tresor.Vorhandene());
    }
}
