using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OwnLedger.Application;
using OwnLedger.Application.Tresor;
using OwnLedger.Infrastructure.Daten;
using OwnLedger.Presentation.Einstellungen;
using OwnLedger.Presentation.Grundlage;
using OwnLedger.Presentation.Navigation;
using OwnLedger.Presentation.Sperre;

namespace OwnLedger.Presentation.Tests;

public partial class OberflaecheTests
{
    [AvaloniaFact]
    public void FortschrittSchaetztDieRestzeit()
    {
        var uhr = new Testuhr();
        var anzeige = new Fortschrittsanzeige(uhr);
        void Nach(double sekunden, int fertig, long bytes, int abschnitt = 1, long gesamt = 340_000_000)
        {
            uhr.Jetzt = uhr.Jetzt.AddSeconds(sekunden);
            anzeige.Zeigen(new("Belege werden hochgeladen", fertig, 500, bytes, gesamt, abschnitt));
        }
        Nach(0, 0, 0);
        Assert.Equal(("Belege werden hochgeladen: 0 von 500, 0,0 von 340,0 MB", "", false), (anzeige.Text, anzeige.Rest, anzeige.Unbestimmt));
        Nach(1, 1, 1_000_000);
        Assert.Equal("", anzeige.Rest); // Nach einer Sekunde wäre das geraten.
        Nach(84, 120, 85_000_000);
        Assert.Equal(("noch etwa 4 Minuten", 25), (anzeige.Rest, anzeige.Prozent));
        for (var i = 0; i < 70; i++) Nach(1, 130, 85_000_000 + i * 100_000);
        Assert.Equal("noch etwa 41 Minuten", anzeige.Rest); // Es zählt die letzte Minute, nicht der schnelle Anfang.
        Nach(0.25, 500, 400_000_000);
        Assert.Equal(100, anzeige.Prozent); // Wiederholte Stücke führen nie über das Ziel hinaus.
        Nach(0.25, 0, 0, abschnitt: 2, gesamt: 0);
        Assert.Equal(("Belege werden hochgeladen: 0 von 500", ""), (anzeige.Text, anzeige.Rest));
    }

    /// <summary>Nimmt das Hochladen an, wird aber erst fertig, wenn der Test es will.</summary>
    private sealed class LangsamerOrt : IOrdnerAnbieter, ISpeicherort
    {
        private readonly Dictionary<string, byte[]> _dateien = [];
        public TaskCompletionSource? Warten { get; set; }
        public Task<ISpeicherort?> Oeffnen(string kennung) => Task.FromResult<ISpeicherort?>(this);
        public string Name => "langsam";
        public Task<bool> Erreichbar(CancellationToken abbruch = default) => Task.FromResult(true);
        public Task<IReadOnlyDictionary<string, long>> Groessen(string ordner, CancellationToken abbruch = default) =>
            Task.FromResult<IReadOnlyDictionary<string, long>>(_dateien.Where(d => ordner.Length == 0 ? !d.Key.Contains('/') : d.Key.StartsWith(ordner + "/", StringComparison.Ordinal)).ToDictionary(d => d.Key[(d.Key.IndexOf('/') + 1)..], d => (long)d.Value.Length));
        public Task<Stream?> Lesen(string pfad, CancellationToken abbruch = default) => Task.FromResult<Stream?>(_dateien.TryGetValue(pfad, out var d) ? new MemoryStream(d) : null);
        public async Task Schreiben(string pfad, Stream inhalt, CancellationToken abbruch = default)
        {
            var ziel = new MemoryStream();
            var puffer = new byte[Math.Max(1, inhalt.Length / 3)];
            ziel.Write(puffer, 0, await inhalt.ReadAsync(puffer, abbruch));
            if (Warten is { } w) await w.Task.WaitAsync(abbruch);
            await inhalt.CopyToAsync(ziel, abbruch);
            _dateien[pfad] = ziel.ToArray();
        }
        public Task Umbenennen(string pfad, string neuerName)
        {
            _dateien.Remove(pfad, out var d);
            _dateien[pfad.Contains('/') ? pfad[..(pfad.IndexOf('/') + 1)] + neuerName : neuerName] = d!;
            return Task.CompletedTask;
        }
        public Task Loeschen(string pfad) { _dateien.Remove(pfad); return Task.CompletedTask; }
    }

    [AvaloniaFact]
    public async Task SynchronisierenZeigtDenFortschrittUndLaesstSichAbbrechen()
    {
        var ort = new LangsamerOrt();
        using var dienste = Testaufbau.Verdrahten(d => d.AddSingleton<IOrdnerAnbieter>(ort));
        var wurzel = dienste.GetRequiredService<WurzelModell>();
        var fenster = new Window { Width = 390, Height = 800, Content = new WurzelAnsicht { DataContext = wurzel } };
        fenster.Show();
        await Einrichten(dienste);
        var (sync, tresor, db) = (wurzel.Synchronisierung, dienste.GetRequiredService<ITresordienst>(), dienste.GetRequiredService<Datenbank>());
        await tresor.SpeicherortSetzen("x");
        for (var i = 0; i < 100 && !sync.Status.StartsWith("Synchronisiert um", StringComparison.Ordinal); i++)
        {
            await sync.Abgleichen(vonHand: false);
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        ort.Warten = new();
        db.Schreiben(a => a.Protokollieren("angelegt", "test", 1, "erste"));
        await Warten(() => sync.Fortschritt.Text.Length > 0);
        Bild(fenster, "fortschritt-fenster");
        Assert.True(sync.FensterOffen);
        Assert.StartsWith("Buchhaltung wird hochgeladen: ", sync.Fortschritt.Text);
        Assert.InRange(sync.Fortschritt.Prozent, 20, 50);
        var balken = fenster.GetVisualDescendants().OfType<Fortschrittsbalken>().Single(b => b.IsEffectivelyVisible);
        Assert.Same(sync.Fortschritt, balken.DataContext);
        var abbrechen = fenster.GetVisualDescendants().OfType<Button>().Single(k => k.IsEffectivelyVisible && k.Content is "Abbrechen");
        abbrechen.Command!.Execute(null);
        await Warten(() => !sync.FensterOffen);
        Assert.Contains("abgebrochen", wurzel.Dialog.Meldung);
        Assert.Equal("Synchronisieren abgebrochen", sync.Status);
        Assert.False(sync.Fortschritt.Laeuft);

        // Danach hält die nächste Änderung nicht wieder auf, und von Hand geht es weiter.
        db.Schreiben(a => a.Protokollieren("angelegt", "test", 1, "zweite"));
        Dispatcher.UIThread.RunJobs();
        Assert.False(sync.FensterOffen);
        ort.Warten = null;
        await sync.Abgleichen(vonHand: true);
        Assert.StartsWith("Synchronisiert um", sync.Status);
        fenster.Close();
    }

    private sealed class TestServer : ICloudkonto
    {
        public string Schluessel => "sftp";
        public string Name => "SFTP";
        public string Hinweis => "Für einen Server mit SSH-Zugang. Beim ersten Mal bestätigst du den Fingerabdruck des Servers.";
        public IReadOnlyList<Anmeldefeld> Felder { get; } =
        [
            new("server", "Server", "files.example.de"), new("benutzer", "Benutzername"), new("passwort", "Passwort", Geheim: true, Pflicht: false),
            new("schluessel", "Privater Schlüssel statt Passwort", Pflicht: false, Mehrzeilig: true), new("offen", "Unverschlüsselt erlauben (unsicher)", Pflicht: false, Schalter: true),
        ];
        public IReadOnlyDictionary<string, string> Vorgaben { get; } = new Dictionary<string, string> { ["benutzer"] = "ich" };
        public bool Verfuegbar => true;
        public bool Angemeldet { get; private set; }
        public bool AnmeldungAbgelaufen => false;
        public Dictionary<string, string>? Zuletzt { get; private set; }
        public Task Anmelden(IReadOnlyDictionary<string, string>? eingaben, CancellationToken abbruch)
        {
            Zuletzt = new(eingaben!);
            if (Zuletzt["passwort"] != "richtig") throw new FachlicherFehler("Der Server nimmt das Passwort nicht an.");
            if (!Zuletzt.ContainsKey(ServerUnbekanntException.Feld)) throw new ServerUnbekanntException("SHA256:abc");
            Angemeldet = true;
            return Task.CompletedTask;
        }
        public void Abmelden() => Angemeldet = false;
        public Task<IReadOnlyList<string>> Ordner() => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<string> OrdnerFuer(Tresoreintrag tresor) => Task.FromResult(tresor.Name);
        public string Kennung(string ordner) => "sftp:" + ordner;
    }

    [AvaloniaFact]
    public async Task ServeranmeldungFragtNachUndBehaeltDieEingaben()
    {
        var server = new TestServer();
        using var dienste = Testaufbau.Verdrahten(d => { d.RemoveAll<ICloudkonto>(); d.AddSingleton<ICloudkonto>(server); });
        var dialog = dienste.GetRequiredService<Dialogmodell>();
        var fenster = new Window { Width = 360, Height = 760, Content = new WurzelAnsicht { DataContext = dienste.GetRequiredService<WurzelModell>() } };
        fenster.Show();
        var holen = dienste.GetRequiredService<SperrModell>().AusCloudCommand.ExecuteAsync(null);
        Assert.Equal("SFTP", dialog.Antworten[0].Text);
        dialog.Antworten[0].Befehl.Execute(null);
        await Warten(() => dialog.Felder.Count == 5);
        Bild(fenster, "anmeldeformular");
        Eingabefeld Feld(string name) => dialog.Felder.Single(f => f.Feld.Schluessel == name);
        Assert.Equal("ich", Feld("benutzer").Wert);

        dialog.Antworten[0].Befehl.Execute(null);
        await Warten(() => dialog.Fehler is not null);
        Assert.Contains("Server", dialog.Fehler);
        Assert.Null(server.Zuletzt);

        (Feld("server").Wert, Feld("passwort").Wert, Feld("offen").An) = ("files.example.de", "falsch", true);
        dialog.Antworten[0].Befehl.Execute(null);
        await Warten(() => dialog.Fehler?.Contains("nimmt das Passwort nicht an", StringComparison.Ordinal) == true);
        Bild(fenster, "anmeldeformular-fehler");
        Assert.Equal(("files.example.de", true), (Feld("server").Wert, Feld("offen").An));

        Feld("passwort").Wert = "richtig";
        dialog.Antworten[0].Befehl.Execute(null);
        await Warten(() => dialog.Titel == "Ist das dein Server?");
        Assert.Contains("SHA256:abc", dialog.Text);
        Assert.Empty(dialog.Felder);
        Bild(fenster, "fingerabdruck");
        Assert.False(server.Angemeldet);
        dialog.Antworten[0].Befehl.Execute(null);
        await holen;
        Assert.True(server.Angemeldet);
        Assert.Equal("ja", server.Zuletzt!["offen"]);
        Assert.Contains("noch kein Tresor", dienste.GetRequiredService<SperrModell>().Fehler);
        fenster.Close();
    }
}
