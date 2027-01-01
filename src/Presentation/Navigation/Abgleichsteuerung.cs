using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnLedger.Application;
using OwnLedger.Application.Tresor;
using OwnLedger.Presentation.Grundlage;

namespace OwnLedger.Presentation.Navigation;

/// <summary>Gleicht nach dem Öffnen, kurz nach Änderungen und vor dem Sperren ab und fragt bei Konflikten nach.</summary>
public sealed partial class Abgleichsteuerung : ObservableObject
{
    private static readonly TimeSpan Wartezeit = TimeSpan.FromSeconds(20);

    private readonly ITresordienst _tresor;
    private readonly IDialoge _dialoge;
    private readonly TimeProvider _uhr;
    private readonly DispatcherTimer _warten;
    private bool _laeuft;
    private bool _konfliktVertagt;

    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _brauchtAufmerksamkeit;
    [ObservableProperty] private bool _sichtbar;

    public Abgleichsteuerung(ITresordienst tresor, IDatenbank datenbank, IDialoge dialoge, TimeProvider uhr)
    {
        (_tresor, _dialoge, _uhr) = (tresor, dialoge, uhr);
        _warten = new(Wartezeit, DispatcherPriority.Background, async (_, _) => { _warten!.Stop(); await Abgleichen(vonHand: false); });
        _warten.Stop();
        datenbank.Geaendert += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            _warten.Stop();
            if (_tresor.Aktueller?.HatSpeicherort == true) { Status = "Noch nicht abgeglichen"; _warten.Start(); }
        });
    }

    /// <summary>Nach dem Entsperren: Tagessicherung und erster Abgleich.</summary>
    public async Task Beginnen()
    {
        _konfliktVertagt = false;
        Anzeigen("");
        try
        {
            if (_tresor.Sicherungen().FirstOrDefault(s => s.Anlass == "automatisch") is not { } letzte || _uhr.GetUtcNow() - letzte.Zeit > TimeSpan.FromHours(20))
                await _tresor.Sichern("automatisch");
        }
        catch (FachlicherFehler e) { _dialoge.Melden("Die tägliche Sicherung ist fehlgeschlagen. " + e.Message, fehler: true); }
        catch (InvalidOperationException) when (_tresor.Zustand != Tresorzustand.Offen) { return; } // Zwischendurch gesperrt oder beendet.
        await Abgleichen(vonHand: false);
    }

    /// <summary>Vor dem Sperren: ein letzter Versuch, ohne Rückfragen.</summary>
    public async Task Beenden()
    {
        _warten.Stop();
        if (_tresor.Zustand != Tresorzustand.Offen || _konfliktVertagt || _laeuft) return;
        try { await _tresor.Abgleichen(); }
        catch (FachlicherFehler) { }
        catch (InvalidOperationException) when (_tresor.Zustand != Tresorzustand.Offen) { }
        catch (Exception e) { Fehlerprotokoll.Fehler("Abgleich vor dem Sperren", e); }
    }

    [RelayCommand]
    private Task JetztAbgleichen() => Abgleichen(vonHand: true);

    public async Task Abgleichen(bool vonHand)
    {
        if (_laeuft || _tresor.Zustand != Tresorzustand.Offen || (_konfliktVertagt && !vonHand)) return;
        _laeuft = true;
        _warten.Stop();
        try
        {
            if (_tresor.Aktueller?.HatSpeicherort == true) Anzeigen("Gleicht ab …");
            var abgleich = await _tresor.Abgleichen();
            switch (abgleich.Ergebnis)
            {
                case Abgleichergebnis.KeinSpeicherort: Anzeigen(""); break;
                case Abgleichergebnis.NichtErreichbar: Anzeigen("Speicherort nicht erreichbar", achtung: vonHand); break;
                case Abgleichergebnis.Konflikt: await KonfliktKlaeren(abgleich); break;
                case Abgleichergebnis.Verschwunden: await VerschwundenKlaeren(vonHand); break;
                default: Abgeglichen(); break;
            }
            if (abgleich.FremdeKopien is { Count: > 0 } kopien && vonHand)
                _dialoge.Melden("Im Speicherort liegen weitere Kopien, vermutlich vom Cloud- oder Syncthing-Abgleich: " + string.Join(", ", kopien));
        }
        catch (FachlicherFehler e)
        {
            Anzeigen("Abgleich fehlgeschlagen", achtung: true);
            _dialoge.Melden(e.Message, fehler: true);
        }
        catch (InvalidOperationException) when (_tresor.Zustand != Tresorzustand.Offen)
        {
            // Zwischendurch gesperrt.
        }
        catch (Exception e)
        {
            // Der Abgleich läuft oft von selbst im Hintergrund. Was dort schiefgeht, darf nie mehr als den Abgleich treffen.
            Fehlerprotokoll.Fehler("Abgleich", e);
            Anzeigen("Abgleich fehlgeschlagen", achtung: true);
            _dialoge.Melden($"Der Abgleich hat nicht geklappt ({e.GetType().Name}). Auf diesem Gerät ist alles gespeichert.", fehler: true);
        }
        finally { _laeuft = false; }
    }

    private async Task KonfliktKlaeren(Abgleich abgleich)
    {
        Anzeigen("Zwei verschiedene Stände", achtung: true);
        string Zeit(Stand s) => $"{s.Zeit.ToLocalTime():dd.MM.yyyy HH:mm} Uhr auf „{s.Geraet}“";
        var wahl = await _dialoge.Waehlen("Zwei verschiedene Stände",
            $"Auf diesem Gerät und am Speicherort wurde unabhängig voneinander gearbeitet. Bitte entscheide, womit du weiterarbeitest. Der andere Stand bleibt als Sicherung erhalten.\n\nDieses Gerät: {Zeit(abgleich.Eigener!)}\nSpeicherort: {Zeit(abgleich.Anderer!)}",
            "Dieses Gerät behalten", "Stand vom Speicherort übernehmen");
        if (wahl is null)
        {
            _konfliktVertagt = true;
            return;
        }
        await _tresor.KonfliktLoesen(wahl == 0 ? Konfliktwahl.EigenenBehalten : Konfliktwahl.AnderenUebernehmen);
        _konfliktVertagt = false;
        Abgeglichen();
    }

    private async Task VerschwundenKlaeren(bool vonHand)
    {
        Anzeigen("Am Speicherort fehlt die Datei", achtung: true);
        if (!vonHand) return;
        if (await _dialoge.Bestaetigen("Datei fehlt am Speicherort", "Dort lag schon einmal ein Stand, jetzt nicht mehr. Vielleicht ist der Ordner noch nicht vollständig übertragen. Soll der Stand dieses Geräts neu angelegt werden?", "Neu anlegen"))
        {
            await _tresor.Abgleichen(verschwundenenNeuAnlegen: true);
            Abgeglichen();
        }
    }

    private void Abgeglichen() => Anzeigen($"Abgeglichen um {_uhr.GetLocalNow():HH:mm}");

    private void Anzeigen(string status, bool achtung = false) =>
        (Status, BrauchtAufmerksamkeit, Sichtbar) = (status, achtung, _tresor.Aktueller?.HatSpeicherort == true);
}
