using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnLedger.Application;
using OwnLedger.Application.Tresor;
using OwnLedger.Presentation.Einstellungen;
using OwnLedger.Presentation.Grundlage;

namespace OwnLedger.Presentation.Navigation;

/// <summary>
/// Synchronisiert nach dem Öffnen, sofort nach jeder Änderung und vor dem Sperren und fragt bei Konflikten nach.
/// Nach dem Öffnen und nach Änderungen sperrt ein Fenster die Bedienung, bis es fertig ist. Das Ergebnis steht als Meldung da.
/// </summary>
public sealed partial class Abgleichsteuerung : ObservableObject
{
    private static readonly TimeSpan Wartezeit = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan Geduld = TimeSpan.FromSeconds(15);

    private readonly ITresordienst _tresor;
    private readonly IDialoge _dialoge;
    private readonly TimeProvider _uhr;
    private readonly Belegsteuerung _belege;
    private readonly DispatcherTimer _warten;
    private bool _laeuft;
    private bool _nochmal;
    private bool _konfliktVertagt;
    private bool _nichtErreichbarGemeldet;
    private int _fensternummer;
    private string? _cloud;

    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _brauchtAufmerksamkeit;
    [ObservableProperty] private bool _sichtbar;

    /// <summary>Das Fenster sperrt die Bedienung, solange synchronisiert wird, und keinen Moment länger.</summary>
    [ObservableProperty] private bool _fensterOffen;
    [ObservableProperty] private string _fensterText = "";
    /// <summary>Hängt die Verbindung, darf der Benutzer nicht minutenlang festsitzen.</summary>
    [ObservableProperty] private bool _fensterAbbrechbar;

    /// <summary>Stand der laufenden Übertragung. Abbrechen lässt den letzten vollständigen Stand gelten.</summary>
    public Fortschrittsanzeige Fortschritt { get; }

    /// <summary>Gemerkt, weil der Tresor schon wieder zu sein kann, wenn das Ergebnis kommt.</summary>
    private (string Mit, string Wer) Speicherort => Anmeldung.Ort(_cloud = _tresor.Aktueller is { } t ? t.Cloud : _cloud);
    private string Ort => Speicherort.Mit;
    private string Laufend => $"Synchronisiere mit {Ort} …";

    public Abgleichsteuerung(ITresordienst tresor, IDatenbank datenbank, IDialoge dialoge, TimeProvider uhr, Belegsteuerung belege)
    {
        (_tresor, _dialoge, _uhr, _belege) = (tresor, dialoge, uhr, belege);
        Fortschritt = new(uhr);
        _warten = new(Wartezeit, DispatcherPriority.Background, async (_, _) =>
        {
            if (_laeuft) return; // Der nächste Takt versucht es wieder.
            _warten!.Stop();
            await Abgleichen(vonHand: false);
        });
        _warten.Stop();
        datenbank.Geaendert += (_, a) => Dispatcher.UIThread.Post(() => Geaendert(a.Nebenbei));
    }

    private async void Geaendert(bool nebenbei)
    {
        if (_tresor.Zustand != Tresorzustand.Offen || _tresor.Aktueller?.HatSpeicherort != true) return;
        Status = "Noch nicht synchronisiert";
        // Ohne Verbindung oder bei vertagtem Konflikt soll nicht jede Änderung aufhalten, ebenso wenig, was die App von selbst ergänzt.
        if (nebenbei || _konfliktVertagt || _nichtErreichbarGemeldet)
        {
            _warten.Stop();
            _warten.Start();
            return;
        }
        FensterZeigen();
        if (_laeuft) _nochmal = true; // Der laufende Stand kennt diese Änderung vielleicht noch nicht.
        else await Abgleichen(vonHand: false);
    }

    private void FensterZeigen()
    {
        if (FensterOffen) return;
        _dialoge.Nebenbei(null);
        (FensterText, FensterAbbrechbar, FensterOffen) = (Laufend, false, true);
        NachGeduldAbbrechbar(++_fensternummer);
    }

    /// <summary>Nach dem Entsperren: Tagessicherung und erstes Synchronisieren.</summary>
    public async Task Beginnen()
    {
        (_konfliktVertagt, _nichtErreichbarGemeldet, _nochmal) = (false, false, false);
        Anzeigen("");
        if (_tresor.Zustand == Tresorzustand.Offen && _tresor.Aktueller?.HatSpeicherort == true) FensterZeigen();
        try
        {
            await SichernUndAbgleichen();
        }
        finally
        {
            FensterOffen = false;
        }
    }

    private async Task SichernUndAbgleichen()
    {
        try
        {
            if (_tresor.Sicherungen().FirstOrDefault(s => s.Anlass == "automatisch") is not { } letzte || _uhr.GetUtcNow() - letzte.Zeit > TimeSpan.FromHours(20))
                await _tresor.Sichern("automatisch");
        }
        catch (FachlicherFehler e) { _dialoge.Melden("Die tägliche Sicherung ist fehlgeschlagen. " + e.Message, fehler: true); }
        catch (InvalidOperationException) when (_tresor.Zustand != Tresorzustand.Offen) { return; } // Zwischendurch gesperrt oder beendet.
        await Abgleichen(vonHand: false);
    }

    /// <summary>Nur das Fenster verschwindet, das Synchronisieren läuft weiter.</summary>
    [RelayCommand]
    public void FensterSchliessen()
    {
        if (!FensterOffen || !FensterAbbrechbar) return;
        FensterOffen = false;
        _dialoge.Nebenbei(Laufend, laeuft: true);
    }

    /// <summary>Vor dem Sperren: ein letzter Versuch, ohne Rückfragen. Die Meldungen stehen schon auf der Sperrseite.</summary>
    public async Task Beenden()
    {
        _warten.Stop();
        FensterOffen = false;
        if (_tresor.Zustand != Tresorzustand.Offen || _tresor.Aktueller?.HatSpeicherort != true || _laeuft) return;
        if (_konfliktVertagt)
        {
            _dialoge.Nebenbei("Noch nicht synchronisiert: Es gibt zwei verschiedene Stände. Nach dem Entsperren kannst du wählen.");
            return;
        }
        const string gescheitert = "Das Synchronisieren hat nicht geklappt. Auf diesem Gerät ist alles gespeichert, nach dem Entsperren folgt ein neuer Versuch.";
        _dialoge.Nebenbei(Laufend, laeuft: true);
        try
        {
            var ergebnis = (await _tresor.Abgleichen()).Ergebnis;
            _dialoge.Nebenbei(ergebnis switch
            {
                Abgleichergebnis.NichtErreichbar => NichtErreichbar,
                Abgleichergebnis.Konflikt => "Noch nicht synchronisiert: Es gibt zwei verschiedene Stände. Nach dem Entsperren kannst du wählen.",
                Abgleichergebnis.Verschwunden => "Nicht synchronisiert: Am Speicherort fehlt die Datei.",
                _ => Erfolg(ergebnis),
            });
        }
        catch (FachlicherFehler e) { _dialoge.Melden(gescheitert + " " + e.Message, fehler: true); }
        catch (InvalidOperationException) when (_tresor.Zustand != Tresorzustand.Offen) { _dialoge.Nebenbei(null); }
        catch (Exception e)
        {
            Fehlerprotokoll.Fehler("Synchronisieren vor dem Sperren", e);
            _dialoge.Melden(gescheitert, fehler: true);
        }
    }

    private string NichtErreichbar => Speicherort.Wer + " ist nicht erreichbar. Auf diesem Gerät ist alles gespeichert, synchronisiert wird später.";

    private string Erfolg(Abgleichergebnis ergebnis) => ergebnis switch
    {
        Abgleichergebnis.Heruntergeladen => $"Erfolgreich synchronisiert: neuester Stand aus {Ort} geladen.",
        Abgleichergebnis.Hochgeladen => $"Erfolgreich synchronisiert: deine Änderungen sind in {Ort}.",
        _ => $"Erfolgreich mit {Ort} synchronisiert, alles ist aktuell.",
    };

    [RelayCommand]
    private Task JetztAbgleichen() => Abgleichen(vonHand: true);

    public async Task Abgleichen(bool vonHand)
    {
        if (_laeuft || _tresor.Zustand != Tresorzustand.Offen || (_konfliktVertagt && !vonHand)) return;
        _laeuft = true;
        _warten.Stop();
        try
        {
            if (_tresor.Aktueller?.HatSpeicherort == true)
            {
                Anzeigen("Synchronisiert …");
                // Ohne Netz soll nicht jede Buchung wieder dieselbe Meldung bringen.
                if (vonHand) { FensterZeigen(); _belege.Fortsetzen(); }
                if (!FensterOffen && (vonHand || !_nichtErreichbarGemeldet)) _dialoge.Nebenbei(Laufend, laeuft: true);
            }
            var abgleich = await Fortschritt.Verfolgen(u => _tresor.Abgleichen(uebertragung: u));
            switch (abgleich.Ergebnis)
            {
                case Abgleichergebnis.KeinSpeicherort: Anzeigen(""); break;
                case Abgleichergebnis.NichtErreichbar:
                    Anzeigen("Speicherort nicht erreichbar", achtung: vonHand);
                    if (vonHand || !_nichtErreichbarGemeldet) Melden(NichtErreichbar);
                    _nichtErreichbarGemeldet = true;
                    break;
                case Abgleichergebnis.Konflikt: await KonfliktKlaeren(abgleich); break;
                case Abgleichergebnis.Verschwunden: await VerschwundenKlaeren(vonHand); break;
                default: Abgeglichen(abgleich.Ergebnis); break;
            }
            if (abgleich.FremdeKopien is { Count: > 0 } kopien && vonHand)
                _dialoge.Melden("Im Speicherort liegen weitere Kopien, vermutlich von der Cloud oder von Syncthing: " + string.Join(", ", kopien));
        }
        catch (OperationCanceledException)
        {
            // Die nächsten Änderungen halten nicht wieder auf, sondern gehen im Hintergrund mit.
            (_nichtErreichbarGemeldet, _nochmal) = (true, false);
            Anzeigen("Synchronisieren abgebrochen", achtung: true);
            Melden("Synchronisieren abgebrochen. Auf diesem Gerät ist alles gespeichert. Beim nächsten Mal geht es dort weiter.");
        }
        catch (FachlicherFehler) when (_nochmal) { } // Zwischendurch wurde gespeichert, gleich folgt ein neuer Lauf.
        catch (FachlicherFehler e)
        {
            Anzeigen("Synchronisieren fehlgeschlagen", achtung: true);
            _dialoge.Melden(e.Message, fehler: true);
        }
        catch (InvalidOperationException) when (_tresor.Zustand != Tresorzustand.Offen)
        {
            // Zwischendurch gesperrt.
            _dialoge.Nebenbei(null);
        }
        catch (Exception e)
        {
            // Synchronisiert wird oft von selbst im Hintergrund. Was dort schiefgeht, darf nie mehr als das Synchronisieren treffen.
            Fehlerprotokoll.Fehler("Synchronisieren", e);
            Anzeigen("Synchronisieren fehlgeschlagen", achtung: true);
            _dialoge.Melden($"Das Synchronisieren hat nicht geklappt ({e.GetType().Name}). Auf diesem Gerät ist alles gespeichert.", fehler: true);
        }
        finally { _laeuft = false; }

        if (_nochmal && _tresor.Zustand == Tresorzustand.Offen)
        {
            _nochmal = false;
            await Abgleichen(vonHand: false);
        }
        (_nochmal, FensterOffen) = (false, false);
    }

    private async Task KonfliktKlaeren(Abgleich abgleich)
    {
        Anzeigen("Zwei verschiedene Stände", achtung: true);
        FensterOffen = false;
        _dialoge.Nebenbei(null);
        string Zeit(Stand s) => $"{s.Zeit.ToLocalTime():dd.MM.yyyy HH:mm} Uhr auf „{s.Geraet}“";
        var wahl = await _dialoge.Waehlen("Zwei verschiedene Stände",
            $"Auf diesem Gerät und am Speicherort wurde unabhängig voneinander gearbeitet. Bitte entscheide, womit du weiterarbeitest. Der andere Stand bleibt als Sicherung erhalten.\n\nDieses Gerät: {Zeit(abgleich.Eigener!)}\nSpeicherort: {Zeit(abgleich.Anderer!)}",
            "Dieses Gerät behalten", "Stand vom Speicherort übernehmen");
        if (wahl is null)
        {
            _konfliktVertagt = true;
            return;
        }
        FensterZeigen();
        await Fortschritt.Verfolgen(async u => { await _tresor.KonfliktLoesen(wahl == 0 ? Konfliktwahl.EigenenBehalten : Konfliktwahl.AnderenUebernehmen, u); return 0; });
        _konfliktVertagt = false;
        Abgeglichen(wahl == 0 ? Abgleichergebnis.Hochgeladen : Abgleichergebnis.Heruntergeladen);
    }

    private async Task VerschwundenKlaeren(bool vonHand)
    {
        Anzeigen("Am Speicherort fehlt die Datei", achtung: true);
        if (!vonHand)
        {
            Melden("Nicht synchronisiert: Am Speicherort fehlt die Datei. In den Einstellungen kannst du sie mit „Jetzt synchronisieren“ neu anlegen.");
            return;
        }
        FensterOffen = false;
        _dialoge.Nebenbei(null);
        if (await _dialoge.Bestaetigen("Datei fehlt am Speicherort", "Dort lag schon einmal ein Stand, jetzt nicht mehr. Vielleicht ist der Ordner noch nicht vollständig übertragen. Soll der Stand dieses Geräts neu angelegt werden?", "Neu anlegen"))
        {
            FensterZeigen();
            await Fortschritt.Verfolgen(u => _tresor.Abgleichen(verschwundenenNeuAnlegen: true, u));
            Abgeglichen(Abgleichergebnis.Hochgeladen);
        }
    }

    private void Abgeglichen(Abgleichergebnis ergebnis)
    {
        _nichtErreichbarGemeldet = false;
        Anzeigen($"Synchronisiert um {_uhr.GetLocalNow():HH:mm}");
        if (!_nochmal) Melden(Erfolg(ergebnis));
        _ = _belege.Pflegen();
    }

    private async void NachGeduldAbbrechbar(int nummer)
    {
        await Task.Delay(Geduld);
        if (nummer == _fensternummer) FensterAbbrechbar = true;
    }

    private void Melden(string text)
    {
        FensterOffen = false;
        _dialoge.Nebenbei(text);
    }

    private void Anzeigen(string status, bool achtung = false) =>
        (Status, BrauchtAufmerksamkeit, Sichtbar) = (status, achtung, _tresor.Aktueller?.HatSpeicherort == true);
}
