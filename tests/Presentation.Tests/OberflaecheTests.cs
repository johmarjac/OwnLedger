using Avalonia.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OwnLedger.Application;
using OwnLedger.Application.Buchen;
using OwnLedger.Application.Tresor;
using OwnLedger.Presentation.Buchen;
using OwnLedger.Infrastructure.Daten;
using OwnLedger.Presentation.Einstellungen;
using OwnLedger.Presentation.Grundlage;
using OwnLedger.Presentation.Navigation;
using OwnLedger.Presentation.Sperre;

using Design = OwnLedger.Presentation.Einstellungen.Design;

namespace OwnLedger.Presentation.Tests;

public partial class OberflaecheTests
{
    private const string Passwort = "Testpasswort 1";

    private sealed class TestSeite(string titel = "Testseite", int reihenfolge = 1) : Seite(new Dialogmodell())
    {
        public override string Titel => titel;
        public override string Symbol => "M0 0h24v24H0z";
        public override int Reihenfolge => reihenfolge;
        public override string? ModulId => "test";
    }

    private sealed class TestUnterseite : Unterseite
    {
        public TestUnterseite() : base(new Dialogmodell()) { }
        public override string Titel => "Bearbeiten";
        public override bool Ungespeichert => true;
    }

    private sealed class TestGeraet : IGeraet
    {
        public bool ErkenntText => true;
        public Task<string?> TextErkennen(byte[] bild) => Task.FromResult<string?>("Baumarkt Quittung 47,11");
        private readonly Dictionary<Guid, byte[]> _schluessel = [];
        public bool Abbrechen { get; set; }
        public string Name => "Testgerät";
        public bool Gestoert { get; set; }
        public Task<string?> BiometrieHindernis() => Gestoert ? throw new UnauthorizedAccessException() : Task.FromResult<string?>(null);
        public bool HatSchluessel(Guid tresor) => _schluessel.ContainsKey(tresor);
        public Task SchluesselHinterlegen(Guid tresor, byte[] schluessel) { _schluessel[tresor] = [.. schluessel]; return Task.CompletedTask; }
        public Task<byte[]?> SchluesselHolen(Guid tresor) => Task.FromResult<byte[]?>(Abbrechen ? null : [.. _schluessel[tresor]]);
        public void SchluesselVergessen(Guid tresor) => _schluessel.Remove(tresor);
        public bool HatKamera => false;
        public Task<byte[]?> FotoAufnehmen() => Task.FromResult<byte[]?>(null);
        public Task<IReadOnlyList<byte[]>?> PdfAnzeigen(byte[] pdf, int hoechstensSeiten) => Task.FromResult<IReadOnlyList<byte[]>?>(null);
    }

    private sealed class Testuhr : TimeProvider
    {
        public DateTimeOffset Jetzt { get; set; } = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Jetzt;
    }

    private static async Task Einrichten(IServiceProvider dienste, string name = "Testfirma")
    {
        var sperre = dienste.GetRequiredService<SperrModell>();
        sperre.AnlegenZeigenCommand.Execute(null);
        (sperre.Name, sperre.Passwort, sperre.Wiederholung) = (name, Passwort, Passwort);
        await sperre.AnlegenCommand.ExecuteAsync(null);
        Assert.Null(sperre.Fehler);
        Assert.True(sperre.IstSchluessel);
        sperre.Kontrolle = sperre.Wiederherstellung[^4..];
        await sperre.SchluesselBestaetigenCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaTheory]
    [InlineData(1100, 750, Design.Hell)]
    [InlineData(1100, 750, Design.Dunkel)]
    [InlineData(390, 800, Design.Hell)]
    [InlineData(390, 800, Design.Dunkel)]
    public async Task EinrichtungUndEinstellungenInAllenGroessen(int breite, int hoehe, Design design)
    {
        using var dienste = Testaufbau.Verdrahten();
        dienste.GetRequiredService<Designwahl>().Aktuell = design;
        var sperre = dienste.GetRequiredService<SperrModell>();
        var fenster = Zeigen(dienste, breite, hoehe, out var ansicht);
        Assert.Equal(design == Design.Dunkel ? ThemeVariant.Dark : ThemeVariant.Light, Avalonia.Application.Current!.ActualThemeVariant);
        Bild(fenster, $"1-willkommen-{breite}-{design}");
        sperre.AnlegenZeigenCommand.Execute(null);
        Bild(fenster, $"2-anlegen-{breite}-{design}");
        (sperre.Name, sperre.Passwort, sperre.Wiederholung) = ("Testfirma", Passwort, Passwort);
        await sperre.AnlegenCommand.ExecuteAsync(null);
        Bild(fenster, $"3-schluessel-{breite}-{design}");
        sperre.Kontrolle = "falsch";
        await sperre.SchluesselBestaetigenCommand.ExecuteAsync(null);
        Assert.NotNull(sperre.Fehler);
        Assert.True(sperre.IstSchluessel);
        sperre.Kontrolle = sperre.Wiederherstellung[^4..];
        await sperre.SchluesselBestaetigenCommand.ExecuteAsync(null);
        Bild(fenster, $"4-uebersicht-{breite}-{design}");
        Assert.Equal(breite < 700, ansicht.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("nurSchmal")).IsVisible);
        Assert.Contains(ansicht.GetVisualDescendants().OfType<TextBlock>(), t => t.Classes.Contains("seite") && t.Text == "Übersicht");
        dienste.GetRequiredService<HauptModell>().Zeigen<EinstellungenSeite>();
        Bild(fenster, $"4b-einstellungen-{breite}-{design}");
        Assert.Equal(breite < 700, ansicht.Classes.Contains("schmal"));
        var frage = dienste.GetRequiredService<IDialoge>().Eingeben("Passwort ändern", "Bitte gib zuerst dein aktuelles Passwort ein.", "Weiter", passwort: true);
        dienste.GetRequiredService<IDialoge>().Melden("Die beiden Passwörter sind verschieden.", fehler: true);
        Bild(fenster, $"5-dialog-{breite}-{design}");
        Assert.True(await dienste.GetRequiredService<WurzelModell>().Zurueck());
        Assert.Null(await frage);
        await dienste.GetRequiredService<WurzelModell>().Sperren();
        Bild(fenster, $"6-gesperrt-{breite}-{design}");
        Assert.True(sperre.IstEntsperren);
        fenster.Close();
    }

    [AvaloniaFact]
    public async Task EntsperrenMitPasswortBiometrieUndWiederherstellung()
    {
        var geraet = new TestGeraet();
        using var dienste = Testaufbau.Verdrahten(d => d.AddSingleton<IGeraet>(geraet));
        var (wurzel, sperre, tresor) = (dienste.GetRequiredService<WurzelModell>(), dienste.GetRequiredService<SperrModell>(), dienste.GetRequiredService<ITresordienst>());
        await Einrichten(dienste);
        Assert.IsType<HauptModell>(wurzel.Inhalt);
        Assert.Equal("", sperre.Wiederherstellung);
        await dienste.GetServices<ISeite>().OfType<EinstellungenSeite>().Single().BiometrieUmschaltenCommand.ExecuteAsync(null);

        await wurzel.Sperren();
        Assert.Same(sperre, wurzel.Inhalt);
        Assert.Equal(Tresorzustand.Gesperrt, tresor.Zustand);

        sperre.Passwort = "ganz falsch!";
        await sperre.EntsperrenCommand.ExecuteAsync(null);
        Assert.NotNull(sperre.Fehler);
        Assert.Equal("", sperre.Passwort);
        Assert.Same(sperre, wurzel.Inhalt);

        geraet.Gestoert = true;
        var seite = dienste.GetServices<ISeite>().OfType<EinstellungenSeite>().Single();
        await wurzel.Starten();
        seite.Laden();
        Assert.False(seite.BiometrieMoeglich);
        Assert.NotNull(seite.BiometrieHinweis);
        geraet.Gestoert = false;
        seite.Laden();
        Assert.True(seite.BiometrieMoeglich);
        await wurzel.Sperren();

        geraet.Abbrechen = true;
        await wurzel.Starten();
        Assert.Same(sperre, wurzel.Inhalt);
        geraet.Abbrechen = false;
        await wurzel.Starten();
        Assert.IsType<HauptModell>(wurzel.Inhalt);
        await wurzel.Sperren();

        sperre.Passwort = Passwort;
        await sperre.EntsperrenCommand.ExecuteAsync(null);
        Assert.IsType<HauptModell>(wurzel.Inhalt);
        var schluessel = await tresor.WiederherstellungErneuern();
        await wurzel.Sperren();

        sperre.WiederherstellenZeigenCommand.Execute(null);
        (sperre.Wiederherstellung, sperre.Passwort, sperre.Wiederholung) = (schluessel, "Neues Passwort 2", "Neues Passwort 2");
        await sperre.WiederherstellenCommand.ExecuteAsync(null);
        Assert.Null(sperre.Fehler);
        Assert.IsType<HauptModell>(wurzel.Inhalt);
        await tresor.PasswortPruefen("Neues Passwort 2");
    }

    [AvaloniaFact]
    public async Task SperrtNachAblaufDerZeit()
    {
        var uhr = new Testuhr();
        using var dienste = Testaufbau.Verdrahten(d => d.AddSingleton<TimeProvider>(uhr));
        var (sperre, tresor) = (dienste.GetRequiredService<Autosperre>(), dienste.GetRequiredService<ITresordienst>());
        dienste.GetRequiredService<WurzelModell>();
        await Einrichten(dienste);
        uhr.Jetzt = uhr.Jetzt.AddMinutes(4);
        Assert.False(sperre.Pruefen());
        sperre.Aktivitaet();
        uhr.Jetzt = uhr.Jetzt.AddMinutes(4);
        Assert.False(sperre.Pruefen());
        uhr.Jetzt = uhr.Jetzt.AddMinutes(2);
        Assert.True(sperre.Pruefen());
        await Warten(() => tresor.Zustand == Tresorzustand.Gesperrt);
        sperre.Minuten = 0;
        uhr.Jetzt = uhr.Jetzt.AddDays(1);
        Assert.False(sperre.Pruefen());
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SperrenOderBeendenWaehrendDerTagessicherungStuerztNichtAb(bool beenden)
    {
        for (var i = 0; i < 25; i++)
        {
            var dienste = Testaufbau.Verdrahten();
            var tresor = dienste.GetRequiredService<ITresordienst>();
            await tresor.Anlegen("Testfirma", Passwort);
            var start = dienste.GetRequiredService<Abgleichsteuerung>().Beginnen();
            await Task.Delay(i % 5);
            if (!beenden) await tresor.Sperren();
            dienste.Dispose();
            await start;
        }
    }

    [AvaloniaTheory]
    [InlineData(0, "von B")]
    [InlineData(1, "von A")]
    [InlineData(null, "von B")]
    public async Task KonfliktFragtNachUndUebernimmtDieWahl(int? antwort, string erwartet)
    {
        var ordner = Directory.CreateTempSubdirectory("ownledger").FullName;
        using var a = Testaufbau.Verdrahten();
        using var b = Testaufbau.Verdrahten();
        a.GetRequiredService<WurzelModell>();
        var wurzel = b.GetRequiredService<WurzelModell>();
        await Einrichten(a);
        var (tresorA, tresorB) = (a.GetRequiredService<ITresordienst>(), b.GetRequiredService<ITresordienst>());
        await tresorA.SpeicherortSetzen(ordner);
        await tresorA.Abgleichen();
        await tresorB.VomSpeicherortHolen(ordner);
        var sperre = b.GetRequiredService<SperrModell>();
        sperre.Neu();
        sperre.Passwort = Passwort;
        await sperre.EntsperrenCommand.ExecuteAsync(null);
        var abgleich = b.GetRequiredService<Abgleichsteuerung>();
        await Warten(() => abgleich.Status.StartsWith("Synchronisiert um", StringComparison.Ordinal));

        a.GetRequiredService<Datenbank>().Schreiben(x => x.Protokollieren("angelegt", "test", 1, "von A"));
        await tresorA.Abgleichen();
        b.GetRequiredService<Datenbank>().Schreiben(x => x.Protokollieren("angelegt", "test", 1, "von B"));
        var lauf = abgleich.Abgleichen(vonHand: false);
        await Warten(() => wurzel.Dialog.Offen);
        if (antwort is { } nr) wurzel.Dialog.Antworten[nr].Befehl.Execute(null);
        else wurzel.Dialog.AbbrechenCommand.Execute(null);
        await lauf;
        Assert.Equal(erwartet, b.GetRequiredService<IAenderungsprotokoll>().Lesen()[0].Inhalt);
        Assert.Equal(antwort is null, abgleich.BrauchtAufmerksamkeit);

        // Vertagt heißt: nicht bei jeder Änderung wieder fragen, aber auf Wunsch schon.
        await abgleich.Abgleichen(vonHand: false);
        Assert.False(wurzel.Dialog.Offen);
        Directory.Delete(ordner, true);
    }

    [AvaloniaFact]
    public void AbgeschaltetesModulVerschwindetAusDerNavigation()
    {
        using var dienste = Testaufbau.Verdrahten(new TestSeite());
        var modell = dienste.GetRequiredService<HauptModell>();
        modell.Beginnen();
        Assert.Equal(["Testseite", "Einstellungen"], modell.Seiten.Select(s => s.Titel));
        Assert.Equal("Testseite", modell.Aktuell!.Titel);
        dienste.GetRequiredService<Modulverwaltung>().Schalten("test", false);
        Assert.Equal("Einstellungen", Assert.Single(modell.Seiten).Titel);
        Assert.Equal("Einstellungen", modell.Aktuell!.Titel);
    }

    private static IEnumerable<string> Synchronisierknoepfe(Window fenster) => fenster.GetVisualDescendants().OfType<Button>()
        .Where(k => k.IsEffectivelyVisible).Select(k => k.Content as string ?? "").Where(t => t is "Verbinden" or "Neu anmelden" || t.Contains("ynchronisieren"));

    private sealed class TestOneDrive : ICloudkonto
    {
        public string Schluessel => "onedrive";
        public string Name => "OneDrive";
        public string Hinweis => "Melde dich im Browser an.";
        public IReadOnlyList<Anmeldefeld> Felder => [];
        public IReadOnlyDictionary<string, string> Vorgaben => new Dictionary<string, string>();
        public TaskCompletionSource Browser { get; set; } = new();
        public bool Verfuegbar => true;
        public bool Angemeldet { get; private set; }
        public bool AnmeldungAbgelaufen { get; set; }
        public async Task Anmelden(IReadOnlyDictionary<string, string>? eingaben, CancellationToken abbruch)
        {
            await Browser.Task.WaitAsync(abbruch);
            Angemeldet = true;
        }
        public void Abmelden() => Angemeldet = false;
        public Task<IReadOnlyList<string>> Ordner() => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<string> OrdnerFuer(Tresoreintrag tresor) => Task.FromResult(tresor.Name);
        public string Kennung(string ordner) => "onedrive:" + ordner;
    }

    [AvaloniaFact]
    public async Task OneDriveVerbindenAbbrechenUndTrennen()
    {
        var oneDrive = new TestOneDrive();
        using var dienste = Testaufbau.Verdrahten(d => { d.RemoveAll<ICloudkonto>(); d.AddSingleton<ICloudkonto>(oneDrive); });
        var (fenster, dialog) = (new Window { Width = 360, Height = 1100, Content = new WurzelAnsicht { DataContext = dienste.GetRequiredService<WurzelModell>() } }, dienste.GetRequiredService<Dialogmodell>());
        fenster.Show();
        var sperre = dienste.GetRequiredService<SperrModell>();
        Bild(fenster, "onedrive-willkommen");
        oneDrive.Browser.SetResult();
        var holen = sperre.AusCloudCommand.ExecuteAsync(null);
        dialog.Antworten[0].Befehl.Execute(null);
        await holen;
        Assert.Contains("noch kein Tresor", sperre.Fehler);
        oneDrive.Abmelden();
        oneDrive.Browser = new();

        await Einrichten(dienste);
        var modell = dienste.GetRequiredService<HauptModell>();
        modell.Zeigen<EinstellungenSeite>();
        var seite = (EinstellungenSeite)modell.Aktuell!;
        Bild(fenster, "onedrive-einstellungen");
        Assert.Equal(["Verbinden"], Synchronisierknoepfe(fenster));

        var verbinden = seite.VerbindenCommand.ExecuteAsync(null);
        Assert.Equal(["OneDrive", "Ordner auf diesem Gerät"], dialog.Antworten.Select(a => a.Text));
        dialog.Antworten[0].Befehl.Execute(null);
        await Warten(() => dialog.Titel.StartsWith("Anmeldung", StringComparison.Ordinal));
        Bild(fenster, "onedrive-anmeldung");
        Assert.True(dialog.Offen);
        dialog.AbbrechenCommand.Execute(null);
        await verbinden;
        Assert.Null(seite.Cloud);
        Assert.False(oneDrive.Angemeldet);
        Assert.Null(dialog.Meldung);

        verbinden = seite.VerbindenCommand.ExecuteAsync(null);
        dialog.Antworten[0].Befehl.Execute(null);
        oneDrive.Browser.SetResult();
        await verbinden;
        Assert.False(dialog.Offen);
        Assert.Same(oneDrive, seite.Cloud);
        Assert.Equal("Verbunden mit OneDrive", seite.VerbundenMit);
        Assert.False(seite.BrauchtAnmeldung);
        Assert.Equal(["Jetzt synchronisieren", "Synchronisieren beenden"], Synchronisierknoepfe(fenster));
        Bild(fenster, "onedrive-verbunden");
        oneDrive.AnmeldungAbgelaufen = true;
        seite.Laden();
        Bild(fenster, "onedrive-abgelaufen");
        Assert.Equal(["Neu anmelden", "Synchronisieren beenden"], Synchronisierknoepfe(fenster));
        oneDrive.AnmeldungAbgelaufen = false;

        // Hier steht kein echtes Konto dahinter: Der erste Abgleich scheitert, verbunden bleibt es trotzdem.
        await seite.ProtokollAnzeigenCommand.ExecuteAsync(null);
        Assert.StartsWith("OwnLedger ", seite.Protokolltext);

        var trennen = seite.SpeicherortTrennenCommand.ExecuteAsync(null);
        dialog.Antworten[0].Befehl.Execute(null);
        await trennen;
        Assert.False(seite.HatSpeicherort);
        Assert.False(oneDrive.Angemeldet);
        fenster.Close();
    }

    [AvaloniaFact]
    public async Task SynchronisierenIstImmerZuSehen()
    {
        var ordner = Directory.CreateTempSubdirectory("ownledger").FullName;
        using var dienste = Testaufbau.Verdrahten();
        var wurzel = dienste.GetRequiredService<WurzelModell>();
        var fenster = new Window { Width = 390, Height = 800, Content = new WurzelAnsicht { DataContext = wurzel } };
        fenster.Show();
        await Einrichten(dienste);
        var (sperre, sync) = (dienste.GetRequiredService<SperrModell>(), wurzel.Synchronisierung);
        Assert.False(sync.FensterOffen); // Ohne Speicherort gibt es nichts zu zeigen.
        await dienste.GetRequiredService<ITresordienst>().SpeicherortSetzen(ordner);

        await wurzel.Sperren();
        Assert.Equal("Erfolgreich synchronisiert: deine Änderungen sind in deinem Ordner.", wurzel.Dialog.Meldung);
        Bild(fenster, "sync-gesperrt");

        // Nach dem Entsperren ein Fenster, das mit dem Synchronisieren verschwindet. Das Ergebnis steht dann als Meldung da.
        List<bool> fensterOffen = [];
        sync.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(sync.FensterOffen)) fensterOffen.Add(sync.FensterOffen); };
        sperre.Passwort = Passwort;
        await sperre.EntsperrenCommand.ExecuteAsync(null);
        await Warten(() => fensterOffen.Count == 2);
        Assert.Equal([true, false], fensterOffen);
        Assert.Equal("Synchronisiere mit deinem Ordner …", sync.FensterText);
        Assert.Equal("Erfolgreich mit deinem Ordner synchronisiert, alles ist aktuell.", wurzel.Dialog.Meldung);

        // Solange es läuft, geht nichts anderes, auch nicht mit der Zurück-Taste. Erst wenn es hängt, gibt es einen Ausweg.
        wurzel.Dialog.Meldung = null;
        sync.FensterOffen = true;
        Bild(fenster, "sync-laeuft");
        Assert.True(wurzel.KannZurueck);
        Assert.True(await wurzel.Zurueck());
        Assert.True(sync.FensterOffen);
        sync.FensterAbbrechbar = true;
        Bild(fenster, "sync-haengt");
        Assert.True(await wurzel.Zurueck());
        Assert.False(sync.FensterOffen);

        await sync.Abgleichen(vonHand: false);
        Assert.Contains("alles ist aktuell", wurzel.Dialog.Meldung);
        Bild(fenster, "sync-meldung");

        // Ohne Verbindung steht es einmal da, nicht nach jeder Buchung.
        Directory.Delete(ordner, true);
        await sync.Abgleichen(vonHand: false);
        Assert.Contains("nicht erreichbar", wurzel.Dialog.Meldung);
        wurzel.Dialog.Meldung = null;
        await sync.Abgleichen(vonHand: false);
        Assert.Null(wurzel.Dialog.Meldung);

        // Einen Fehler, den man noch liest, verdrängt das Synchronisieren nicht.
        wurzel.Dialog.Melden("Wichtig", fehler: true);
        await sync.Abgleichen(vonHand: true);
        Assert.Equal("Wichtig", wurzel.Dialog.Meldung);
        fenster.Close();
    }

    [AvaloniaFact]
    public async Task JedeAenderungWirdSofortSynchronisiertUndSperrtSolange()
    {
        var ordner = Directory.CreateTempSubdirectory("ownledger").FullName;
        using var dienste = Testaufbau.Verdrahten();
        var wurzel = dienste.GetRequiredService<WurzelModell>();
        var fenster = new Window { Width = 390, Height = 800, Content = new WurzelAnsicht { DataContext = wurzel } };
        fenster.Show();
        await Einrichten(dienste);
        var (sync, tresor, db) = (wurzel.Synchronisierung, dienste.GetRequiredService<ITresordienst>(), dienste.GetRequiredService<Datenbank>());
        var inhalt = fenster.GetVisualDescendants().OfType<ContentControl>().First(c => c.Content == wurzel.Inhalt);
        void Aendern(string text, bool nebenbei = false) => db.Schreiben(a => a.Protokollieren("angelegt", "test", 1, text), nebenbei);

        // Ohne Speicherort stört nichts.
        Aendern("ohne");
        Dispatcher.UIThread.RunJobs();
        Assert.False(sync.FensterOffen);

        await tresor.SpeicherortSetzen(ordner);
        wurzel.Dialog.Melden("3 Umsätze eingelesen.");
        Aendern("erste");
        Dispatcher.UIThread.RunJobs();
        Assert.True(sync.FensterOffen);
        Assert.False(inhalt.IsEffectivelyEnabled);
        // Kommt während des Laufs noch etwas dazu, geht auch das gleich mit.
        Aendern("zweite");
        await Warten(() => !sync.FensterOffen);
        Assert.True(inhalt.IsEffectivelyEnabled);
        Assert.StartsWith("3 Umsätze eingelesen.\nErfolgreich", wurzel.Dialog.Meldung);
        Assert.Equal(Abgleichergebnis.Aktuell, (await tresor.Abgleichen()).Ergebnis);

        // Was die App von selbst ergänzt, hält niemanden auf.
        Aendern("erkannter Text", nebenbei: true);
        Dispatcher.UIThread.RunJobs();
        Assert.False(sync.FensterOffen);
        Assert.Equal("Noch nicht synchronisiert", sync.Status);

        // Ohne Verbindung nur beim ersten Mal.
        Directory.Delete(ordner, true);
        Aendern("dritte");
        Dispatcher.UIThread.RunJobs();
        await Warten(() => !sync.FensterOffen);
        Assert.Contains("nicht erreichbar", wurzel.Dialog.Meldung);
        Aendern("vierte");
        Dispatcher.UIThread.RunJobs();
        Assert.False(sync.FensterOffen);
        fenster.Close();
    }

    [AvaloniaFact]
    public async Task BelegeWerdenNachEingestellterZeitFreigegebenUndBeimOeffnenGeladen()
    {
        var ordner = Directory.CreateTempSubdirectory("ownledger").FullName;
        var uhr = new Testuhr();
        using var dienste = Testaufbau.Verdrahten(d => d.AddSingleton<TimeProvider>(uhr));
        dienste.GetRequiredService<WurzelModell>();
        await Einrichten(dienste);
        var (tresor, belege, steuerung) = (dienste.GetRequiredService<ITresordienst>(), dienste.GetRequiredService<IBelege>(), dienste.GetRequiredService<Belegsteuerung>());
        var beleg = belege.Aufnehmen("rechnung.xml", "<?xml version=\"1.0\"?><a/>"u8.ToArray());
        await tresor.SpeicherortSetzen(ordner);
        // Das Synchronisieren nach dem Einrichten kann noch laufen.
        for (var i = 0; i < 100 && !File.Exists(Path.Combine(ordner, "belege", beleg.Id.ToString("N") + ".bin")); i++)
        {
            await dienste.GetRequiredService<Abgleichsteuerung>().Abgleichen(vonHand: false);
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
        var seite = dienste.GetServices<ISeite>().OfType<EinstellungenSeite>().Single();
        Assert.Equal(0, seite.Belegzeit.Wert);
        uhr.Jetzt = uhr.Jetzt.AddDays(8);
        seite.Belegzeit = seite.Belegzeiten.Single(b => b.Wert == 7);
        await Warten(() => steuerung.Status.StartsWith("0 von 1 Belegen", StringComparison.Ordinal));
        Assert.False(belege.Vorhanden(beleg));

        var ansicht = new BelegAnsehen(dienste.GetRequiredService<Buchungsdienste>(), beleg);
        await ansicht.Vorschau;
        Assert.True(belege.Vorhanden(beleg));
        Assert.DoesNotContain("geladen …", ansicht.Hinweis ?? "");

        uhr.Jetzt = uhr.Jetzt.AddDays(8);
        await steuerung.Pflegen(gleich: true);
        Assert.False(belege.Vorhanden(beleg));
        seite.Belegzeit = seite.Belegzeiten[0];
        await Warten(() => steuerung.Status.StartsWith("1 von 1 Belegen", StringComparison.Ordinal));
        Assert.True(belege.Vorhanden(beleg));
    }

    /// <summary>Ein Speicherort, der unerwartete Ausnahmen wirft, wie das Netzteil von Android.</summary>
    private sealed class KaputterOrt : IOrdnerAnbieter, ISpeicherort
    {
        public TaskCompletionSource? Warten { get; set; }
        public Task<ISpeicherort?> Oeffnen(string kennung) => Task.FromResult<ISpeicherort?>(this);
        public string Name => "kaputt";
        public async Task<bool> Erreichbar(CancellationToken abbruch = default)
        {
            if (Warten is { } w) await w.Task;
            throw new NotSupportedException("unerwartet");
        }
        public Task<IReadOnlyDictionary<string, long>> Groessen(string ordner, CancellationToken abbruch = default) => throw new NotSupportedException();
        public Task<Stream?> Lesen(string pfad, CancellationToken abbruch = default) => throw new NotSupportedException();
        public Task Schreiben(string pfad, Stream inhalt, CancellationToken abbruch = default) => throw new NotSupportedException();
        public Task Umbenennen(string pfad, string neuerName) => throw new NotSupportedException();
        public Task Loeschen(string pfad) => throw new NotSupportedException();
    }

    [AvaloniaFact]
    public async Task GescheiterterAbgleichVerhindertWederSperrenNochEntsperren()
    {
        var ort = new KaputterOrt();
        using var dienste = Testaufbau.Verdrahten(d => d.AddSingleton<IOrdnerAnbieter>(ort));
        var wurzel = dienste.GetRequiredService<WurzelModell>();
        await Einrichten(dienste);
        var (tresor, sperre) = (dienste.GetRequiredService<ITresordienst>(), dienste.GetRequiredService<SperrModell>());
        await tresor.SpeicherortSetzen("x");
        var dialog = dienste.GetRequiredService<Dialogmodell>();
        // Der Abgleich nach dem Einrichten kann noch laufen, dann zählt dessen Ergebnis.
        for (var i = 0; i < 100 && dialog.Meldung is null; i++)
        {
            await dienste.GetRequiredService<HauptModell>().Abgleich.Abgleichen(vonHand: true);
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
        Assert.Contains("nicht geklappt", dialog.Meldung);

        // Sofort wieder entsperren, während das Sperren noch am Abgleich hängt.
        ort.Warten = new();
        var sperren = wurzel.Sperren();
        Assert.Same(sperre, wurzel.Inhalt);
        sperre.Passwort = Passwort;
        var entsperren = sperre.EntsperrenCommand.ExecuteAsync(null);
        Assert.False(entsperren.IsCompleted);
        ort.Warten.SetResult();
        ort.Warten = null;
        await sperren;
        await entsperren;
        Dispatcher.UIThread.RunJobs();
        Assert.Null(sperre.Fehler);
        Assert.Equal(Tresorzustand.Offen, tresor.Zustand);
        Assert.NotSame(sperre, wurzel.Inhalt);

        await wurzel.Sperren();
        Assert.Equal(Tresorzustand.Gesperrt, tresor.Zustand);
    }

    [AvaloniaTheory, InlineData(false), InlineData(true)]
    public async Task ErneutesTippenAufMehrFuehrtZurListe(bool finger)
    {
        using var dienste = Testaufbau.Verdrahten();
        await Einrichten(dienste);
        var modell = dienste.GetRequiredService<HauptModell>();
        var fenster = new Window { Width = 360, Height = 720, Content = new HauptAnsicht { DataContext = modell } };
        fenster.Show();
        Dispatcher.UIThread.RunJobs();
        void mehr()
        {
            var eintrag = fenster.GetVisualDescendants().OfType<ListBoxItem>().Single(e => e.DataContext is MehrSeite);
            var mitte = eintrag.TranslatePoint(new(eintrag.Bounds.Width / 2, eintrag.Bounds.Height / 2), fenster)!.Value;
            if (finger)
            {
                var beruehrung = fenster.TouchBegin(mitte);
                // Länger als die Schwelle, ab der es nicht mehr als Tippen zählt.
                Thread.Sleep(400);
                Dispatcher.UIThread.RunJobs();
                fenster.TouchEnd(beruehrung, mitte);
            }
            else
            {
                fenster.MouseDown(mitte, MouseButton.Left);
                fenster.MouseUp(mitte, MouseButton.Left);
            }
            Dispatcher.UIThread.RunJobs();
        }
        modell.Schmal = true;
        modell.Beginnen();
        Dispatcher.UIThread.RunJobs();
        mehr();
        var liste = Assert.IsType<MehrSeite>(modell.Aktuell);
        mehr();
        Assert.Same(liste, modell.Aktuell);
        liste.ZeigenCommand.Execute(liste.Seiten.Last());
        Assert.IsType<EinstellungenSeite>(modell.Aktuell);
        mehr();
        Assert.Same(liste, modell.Aktuell);
        fenster.Close();
    }

    [AvaloniaFact]
    public async Task SchmaleLeisteFasstWeitereSeitenUnterMehrZusammen()
    {
        using var dienste = Testaufbau.Verdrahten([.. Enumerable.Range(1, 7).Select(i => new TestSeite("Seite " + i, i))]);
        var modell = dienste.GetRequiredService<HauptModell>();
        modell.Beginnen();
        Assert.Equal(8, modell.Leiste.Count);
        modell.Schmal = true;
        Assert.Equal(["Seite 1", "Seite 2", "Seite 3", "Seite 4", "Mehr"], modell.Leiste.Select(s => s.Titel));
        modell.Gewaehlt = modell.Leiste[4];
        Assert.Equal("Mehr", modell.Kopf);
        Assert.Equal(["Seite 5", "Seite 6", "Seite 7", "Einstellungen"], ((MehrSeite)modell.Aktuell!).Seiten.Select(s => s.Titel));
        ((MehrSeite)modell.Aktuell!).ZeigenCommand.Execute(modell.Seiten[5]);
        Assert.Equal("Seite 6", modell.Kopf);
        Assert.Equal("Mehr", modell.Gewaehlt!.Titel);
        Assert.True(modell.KannZurueck);
        Assert.True(await modell.Zurueck());
        Assert.Equal("Mehr", modell.Kopf);
        Assert.True(await modell.Zurueck());
        Assert.Equal("Seite 1", modell.Kopf);
        Assert.False(await modell.Zurueck());
    }

    [AvaloniaFact]
    public async Task UnterseiteFragtVorDemVerwerfen()
    {
        using var dienste = Testaufbau.Verdrahten(new TestSeite());
        var (modell, dialog) = (dienste.GetRequiredService<HauptModell>(), dienste.GetRequiredService<Dialogmodell>());
        modell.Beginnen();
        modell.Aktuell!.Unterseite = new TestUnterseite();
        Assert.Equal("Bearbeiten", modell.Kopf);
        var zurueck = modell.Zurueck();
        dialog.AbbrechenCommand.Execute(null);
        await zurueck;
        Assert.Equal("Bearbeiten", modell.Kopf);
        zurueck = modell.Zurueck();
        dialog.Antworten[0].Befehl.Execute(null);
        await zurueck;
        Assert.Equal("Testseite", modell.Kopf);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SeiteBleibtGewaehltWennDieTastaturOffenIst(bool tastaturOffen)
    {
        using var dienste = Testaufbau.Verdrahten(new TestSeite());
        var fenster = Zeigen(dienste, 390, 800, out var ansicht);
        await Einrichten(dienste);
        ansicht.Classes.Set("tippt", tastaturOffen);
        Zeichnen(fenster);
        Assert.Equal("Testseite", dienste.GetRequiredService<HauptModell>().Aktuell!.Titel);
        var leiste = ansicht.GetVisualDescendants().OfType<ListBox>().Single(l => l.Classes.Contains("nav"));
        Assert.Equal(0, leiste.SelectedIndex);
        Assert.Equal(!tastaturOffen, leiste.IsEffectivelyVisible);
        fenster.Close();
    }

    [AvaloniaFact]
    public void AnsichtLaesstSichAbhaengenUndWiederEinsetzen()
    {
        using var dienste = Testaufbau.Verdrahten();
        var fenster = Zeigen(dienste, 390, 800, out var ansicht);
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
        Assert.Equal(new Thickness(0, 48, 0, 24), WurzelAnsicht.Raender(leisten, 0));
        Assert.Equal(new Thickness(0, 48, 0, 320), WurzelAnsicht.Raender(leisten, 320));
    }

    private static Window Zeigen(IServiceProvider dienste, int breite, int hoehe, out WurzelAnsicht ansicht)
    {
        ansicht = new WurzelAnsicht { DataContext = dienste.GetRequiredService<WurzelModell>() };
        var fenster = new Window { Width = breite, Height = hoehe, Content = ansicht };
        fenster.Show();
        Zeichnen(fenster);
        return fenster;
    }

    private static async Task Warten(Func<bool> bedingung)
    {
        for (var i = 0; i < 500 && !bedingung(); i++) await Task.Delay(10);
        Assert.True(bedingung());
    }

    private static void Bild(Window fenster, string name)
    {
        Zeichnen(fenster);
        Assert.DoesNotContain(fenster.GetVisualDescendants().OfType<UserControl>(), a => a.Content is null);
        if (Environment.GetEnvironmentVariable("BILDER") is { } ziel)
            fenster.CaptureRenderedFrame()!.Save(Path.Combine(ziel, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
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
