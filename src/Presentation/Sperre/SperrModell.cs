using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnLedger.Application;
using OwnLedger.Application.Tresor;
using OwnLedger.Presentation.Grundlage;

namespace OwnLedger.Presentation.Sperre;

public enum Sperransicht { Willkommen, Anlegen, Schluessel, Entsperren, Wiederherstellen }

/// <summary>Alles vor dem Öffnen: einrichten, entsperren, wiederherstellen.</summary>
public sealed partial class SperrModell : Modell
{
    private readonly ITresordienst _tresor;
    private readonly IGeraet _geraet;
    private readonly IFensterdienst _fenster;
    private readonly IGeraeteEinstellungen _einstellungen;
    private readonly IReadOnlyList<ICloudkonto> _konten;
    private readonly Fehlerprotokoll _protokoll;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IstWillkommen), nameof(IstAnlegen), nameof(IstSchluessel), nameof(IstEntsperren), nameof(IstWiederherstellen))]
    private Sperransicht _ansicht;

    [ObservableProperty] private IReadOnlyList<Tresoreintrag> _tresore = [];
    [ObservableProperty] private Tresoreintrag? _gewaehlt;
    [ObservableProperty] private bool _hatBiometrie;
    [ObservableProperty] private bool _hatTresore;

    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _passwort = "";
    [ObservableProperty] private string _wiederholung = "";
    [ObservableProperty] private string _wiederherstellung = "";
    [ObservableProperty] private string _kontrolle = "";

    /// <summary>Fehler zu den Eingaben, direkt beim Formular.</summary>
    [ObservableProperty] private string? _fehler;

    /// <summary>Steht auf der Sperrseite, bis der Tresor offen ist.</summary>
    [ObservableProperty] private string? _hinweis;

    public SperrModell(ITresordienst tresor, IGeraet geraet, IFensterdienst fenster, IGeraeteEinstellungen einstellungen, IEnumerable<ICloudkonto> konten, Fehlerprotokoll protokoll, IDialoge dialoge) : base(dialoge)
    {
        (_tresor, _geraet, _fenster, _einstellungen, _konten, _protokoll) = (tresor, geraet, fenster, einstellungen, [.. konten.Where(k => k.Verfuegbar)], protokoll);
        Neu();
    }

    /// <summary>Einrichtung ist abgeschlossen oder der Tresor wurde entsperrt.</summary>
    public event EventHandler? Fertig;

    /// <summary>Läuft noch, solange der Tresor abgeglichen und geschlossen wird.</summary>
    internal Task Sperrvorgang { get; set; } = Task.CompletedTask;

    public bool CloudVerfuegbar => _konten.Count > 0;
    public bool IstWillkommen => Ansicht == Sperransicht.Willkommen;
    public bool IstAnlegen => Ansicht == Sperransicht.Anlegen;
    public bool IstSchluessel => Ansicht == Sperransicht.Schluessel;
    public bool IstEntsperren => Ansicht == Sperransicht.Entsperren;
    public bool IstWiederherstellen => Ansicht == Sperransicht.Wiederherstellen;
    public string Passwortregeltext { get; } = $"Mindestens {Passwortregel.Mindestlaenge} Zeichen. Gut sind mehrere Wörter hintereinander. Niemand kann das Passwort zurücksetzen.";

    /// <summary>Setzt alles zurück, auch eingegebene Passwörter.</summary>
    public void Neu()
    {
        Passwort = Wiederholung = Wiederherstellung = Kontrolle = Name = "";
        Fehler = null;
        Tresore = _tresor.Vorhandene();
        HatTresore = Tresore.Count > 0;
        var zuletzt = _einstellungen.Lesen("tresor.zuletzt");
        Gewaehlt = Tresore.FirstOrDefault(t => t.Id.ToString() == zuletzt) ?? Tresore.FirstOrDefault();
        // Auch bei gleicher Auswahl kann Biometrie seit dem letzten Mal ein- oder ausgeschaltet worden sein.
        HatBiometrie = Gewaehlt is { } g && _geraet.HatSchluessel(g.Id);
        Ansicht = HatTresore ? Sperransicht.Entsperren : Sperransicht.Willkommen;
    }

    /// <summary>Fragt direkt nach dem Start nach Fingerabdruck oder Gesicht, wenn das eingerichtet ist.</summary>
    public Task BiometrieAnbieten() => IstEntsperren && HatBiometrie ? BiometrischOeffnen() : Task.CompletedTask;

    public bool Zurueck()
    {
        if (Ansicht is not (Sperransicht.Anlegen or Sperransicht.Wiederherstellen or Sperransicht.Willkommen) || (IstWillkommen && !HatTresore)) return false;
        Neu();
        return true;
    }

    partial void OnGewaehltChanged(Tresoreintrag? value)
    {
        HatBiometrie = value is not null && _geraet.HatSchluessel(value.Id);
        (Passwort, Fehler) = ("", null);
    }

    [RelayCommand] private void AnlegenZeigen() => (Ansicht, Fehler) = (Sperransicht.Anlegen, null);
    [RelayCommand] private void WillkommenZeigen() => (Ansicht, Fehler) = (Sperransicht.Willkommen, null);
    [RelayCommand] private void WiederherstellenZeigen() => (Ansicht, Fehler) = (Sperransicht.Wiederherstellen, null);
    [RelayCommand] private void ZurueckGehen() => Zurueck();

    [RelayCommand]
    private Task Anlegen() => MitFehlertext(async () =>
    {
        if (string.IsNullOrWhiteSpace(Name)) throw new FachlicherFehler("Bitte gib deinem Unternehmen einen Namen.");
        if (Passwortregel.Pruefen(Passwort) is { } regel) throw new FachlicherFehler(regel);
        if (Passwort != Wiederholung) throw new FachlicherFehler("Die beiden Passwörter sind verschieden.");
        Wiederherstellung = await _tresor.Anlegen(Name, Passwort);
        Passwort = Wiederholung = Kontrolle = "";
        Ansicht = Sperransicht.Schluessel;
    });

    [RelayCommand]
    private Task SchluesselKopieren() => Ausfuehren(async () =>
    {
        await _fenster.Kopieren(Wiederherstellung);
        Dialoge.Melden("Kopiert. Speichere den Schlüssel an einem sicheren Ort und nicht auf diesem Gerät.");
    });

    /// <summary>Weiter geht es erst, wenn der Schlüssel nachweislich notiert ist.</summary>
    [RelayCommand]
    private Task SchluesselBestaetigen() => MitFehlertext(() =>
    {
        if (!string.Equals(Kontrolle.Trim(), Wiederherstellung[^4..], StringComparison.OrdinalIgnoreCase))
            throw new FachlicherFehler("Die letzten vier Zeichen stimmen nicht. Bitte prüfe deine Notiz.");
        Abschliessen();
        return Task.CompletedTask;
    });

    [RelayCommand]
    private Task Entsperren() => MitFehlertext(async () =>
    {
        if (Gewaehlt is not { } tresor) return;
        try { await _tresor.Oeffnen(tresor.Id, Passwort); }
        finally { Passwort = ""; }
        Abschliessen();
    });

    [RelayCommand]
    private Task BiometrischOeffnen() => MitFehlertext(async () =>
    {
        if (Gewaehlt is not { } tresor) return;
        byte[]? schluessel;
        try { schluessel = await _geraet.SchluesselHolen(tresor.Id); }
        finally { HatBiometrie = _geraet.HatSchluessel(tresor.Id); }
        if (schluessel is null) return;
        try { await _tresor.OeffnenMitDatenschluessel(tresor.Id, schluessel); }
        finally { Array.Clear(schluessel); }
        Abschliessen();
    });

    [RelayCommand]
    private Task Wiederherstellen() => MitFehlertext(async () =>
    {
        if (Gewaehlt is not { } tresor) return;
        if (Passwortregel.Pruefen(Passwort) is { } regel) throw new FachlicherFehler("Neues Passwort: " + regel);
        if (Passwort != Wiederholung) throw new FachlicherFehler("Die beiden Passwörter sind verschieden.");
        await _tresor.OeffnenMitWiederherstellung(tresor.Id, Wiederherstellung);
        await _tresor.PasswortAendern(Passwort);
        Dialoge.Melden("Das neue Passwort gilt ab jetzt. Der Wiederherstellungsschlüssel bleibt gleich.");
        Abschliessen();
    });

    [RelayCommand]
    private Task AusOrdner() => MitFehlertext(async () =>
    {
        if (await _fenster.OrdnerWaehlen("Ordner mit dem Tresor wählen") is not { } kennung) return;
        await Holen(kennung);
    });

    [RelayCommand]
    private Task AusCloud() => MitFehlertext(async () =>
    {
        if (await Anmeldung.Waehlen(Dialoge, "Wo liegt dein Tresor?", "Nimm denselben Weg wie auf dem ersten Gerät.", _konten) is not { } gewaehlt) return;
        var konto = _konten[gewaehlt];
        await Anmeldung.Zeigen(Dialoge, konto);
        var ordner = await konto.Ordner();
        if (ordner.Count == 0) throw new FachlicherFehler($"Bei {konto.Name} liegt noch kein Tresor. Verbinde zuerst das andere Gerät in den Einstellungen.");
        var wahl = ordner.Count == 1 ? 0 : await Dialoge.Waehlen("Welcher Tresor?", "Dort liegen mehrere.", [.. ordner]);
        if (wahl is { } nr) await Holen(konto.Kennung(ordner[nr]));
    });

    private async Task Holen(string kennung)
    {
        Tresoreintrag? eintrag = null;
        await Dialoge.WaehrendDessen("Tresor holen", "Die Buchhaltung kommt auf dieses Gerät. Belege werden erst geladen, wenn du sie öffnest.", async u => eintrag = await _tresor.VomSpeicherortHolen(kennung, u));
        Hinzugefuegt(eintrag!);
    }

    [RelayCommand]
    private Task AusDatei() => MitFehlertext(async () =>
    {
        await using var datei = await _fenster.DateiOeffnen("Exportdatei wählen", "olbackup");
        if (datei is not null) Hinzugefuegt(await _tresor.Importieren(datei));
    });

    /// <summary>Der Tresor ist dafür kurz offen, die Sperrseite bleibt aber stehen. So lässt sich prüfen und retten, was es nur hier gibt.</summary>
    [RelayCommand]
    private Task Entfernen() => MitFehlertext(async () =>
    {
        if (Gewaehlt is not { } tresor) return;
        if (await Dialoge.Eingeben($"„{tresor.Name}“ entfernen", "Der Tresor verschwindet nur von diesem Gerät. Bitte gib dafür sein Passwort ein.", "Weiter", passwort: true) is not { } passwort) return;
        var ort = Anmeldung.Ort(tresor.Cloud).Mit;
        try
        {
            await _tresor.Oeffnen(tresor.Id, passwort);
            if (await GrundFuerVerlust(tresor, ort) is { } grund)
            {
                switch (await Dialoge.Waehlen("Daten gehen verloren", $"{grund} Entfernst du den Tresor jetzt, ist das endgültig weg, auch die Sicherungen auf diesem Gerät. Speichere vorher einen Export an einem anderen Ort.", "Zuerst exportieren", "Ohne Export entfernen"))
                {
                    case 0:
                        if (await Exportausgabe.Speichern(_fenster, _tresor, Dialoge) is not { } vollstaendig) return;
                        if (!await Dialoge.Bestaetigen("Jetzt entfernen?", $"Der Export ist gespeichert. Mit ihm und deinem Passwort holst du „{tresor.Name}“ zurück{(vollstaendig ? "" : ", nur die fehlenden Belege nicht")}.", "Entfernen")) return;
                        break;
                    case 1:
                        if (!await Dialoge.Bestaetigen("Wirklich ohne Export?", $"„{tresor.Name}“ lässt sich danach nicht vollständig wiederherstellen.", "Endgültig entfernen")) return;
                        break;
                    default: return;
                }
            }
            else if (!await Dialoge.Bestaetigen("Vom Gerät entfernen?", $"„{tresor.Name}“ liegt auf dem neuesten Stand in {ort} und bleibt dort. Über „Weiteren Tresor hinzufügen“ holst du ihn wieder. Die Sicherungen auf diesem Gerät werden gelöscht.", "Entfernen")) return;
        }
        finally { await _tresor.Sperren(); }

        await _tresor.VomGeraetEntfernen(tresor.Id);
        _geraet.SchluesselVergessen(tresor.Id);
        Neu();
        if (tresor.Cloud is { } cloud && Tresore.All(t => t.Cloud != cloud)) _konten.FirstOrDefault(k => k.Schluessel == cloud)?.Abmelden();
        Dialoge.Melden($"„{tresor.Name}“ ist von diesem Gerät entfernt.");
    });

    /// <summary>Synchronisiert ein letztes Mal. Null, wenn danach alles am Speicherort liegt.</summary>
    private async Task<string?> GrundFuerVerlust(Tresoreintrag tresor, string ort)
    {
        if (!tresor.HatSpeicherort) return "Dieser Tresor liegt nur auf diesem Gerät.";
        var ergebnis = Abgleichergebnis.NichtErreichbar;
        try { await Dialoge.WaehrendDessen("Letztes Synchronisieren", $"OwnLedger prüft, ob alles in {ort} liegt.", async u => ergebnis = (await _tresor.Abgleichen(uebertragung: u)).Ergebnis); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Fehlerprotokoll.Fehler("Entfernen", e);
            return $"Das letzte Synchronisieren mit {ort} hat nicht geklappt. Was sich seitdem geändert hat, liegt vielleicht nur auf diesem Gerät.";
        }
        return ergebnis switch
        {
            Abgleichergebnis.Aktuell or Abgleichergebnis.Hochgeladen or Abgleichergebnis.Heruntergeladen => null,
            Abgleichergebnis.Konflikt => $"Hier und in {ort} gibt es zwei verschiedene Stände. Der von diesem Gerät liegt nur hier.",
            Abgleichergebnis.Verschwunden => $"In {ort} fehlt dieser Tresor, er liegt nur noch auf diesem Gerät.",
            _ => $"Die Verbindung mit {ort} klappt gerade nicht. Was seit dem letzten Synchronisieren dazukam, liegt nur auf diesem Gerät.",
        };
    }

    private void Hinzugefuegt(Tresoreintrag eintrag)
    {
        _einstellungen.Schreiben("tresor.zuletzt", eintrag.Id.ToString());
        Neu();
        Dialoge.Melden("Der Tresor ist auf dem Gerät. Öffne ihn mit deinem Passwort.");
    }

    private void Abschliessen()
    {
        _einstellungen.Schreiben("tresor.zuletzt", _tresor.Aktueller!.Id.ToString());
        Neu();
        Fertig?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Auch ohne offenen Tresor erreichbar, falls sich gerade der nicht öffnen lässt.</summary>
    [RelayCommand] private Task ProtokollSpeichern() => Ausfuehren(() => Protokollausgabe.Speichern(_fenster, _protokoll));

    private Task MitFehlertext(Func<Task> aktion) => Ausfuehren(async () =>
    {
        Fehler = null;
        await Sperrvorgang.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        try { await aktion(); }
        catch (FachlicherFehler e) { Fehler = e.Message; }
    });
}
