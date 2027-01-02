using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnLedger.Application.Tresor;
using OwnLedger.Presentation.Einstellungen;
using OwnLedger.Presentation.Grundlage;
using OwnLedger.Presentation.Navigation;
using OwnLedger.Presentation.Sperre;

namespace OwnLedger.Presentation;

/// <summary>Wechselt zwischen Sperrseite und geöffnetem Tresor.</summary>
public sealed partial class WurzelModell : ObservableObject
{
    private readonly ITresordienst _tresor;
    private readonly HauptModell _haupt;
    private readonly SperrModell _sperre;

    private GewaehlteDatei? _uebergeben;

    [ObservableProperty] private object _inhalt;

    public WurzelModell(ITresordienst tresor, HauptModell haupt, SperrModell sperre, Dialogmodell dialog, Autosperre autosperre, Updatesteuerung updates)
    {
        (_tresor, _haupt, _sperre, Dialog, Autosperre) = (tresor, haupt, sperre, dialog, autosperre);
        _inhalt = sperre;
        sperre.Fertig += async (_, _) =>
        {
            Inhalt = haupt;
            haupt.Beginnen();
            autosperre.Aktivitaet();
            await UebergebeneDateiOeffnen();
            await haupt.Abgleich.Beginnen();
            await updates.Beginnen();
        };
        updates.Vorbereiten = async () =>
        {
            if (!Offen) return true;
            if (!await haupt.EingabenVerwerfen()) return false;
            await Sperren();
            return true;
        };
        autosperre.Abgelaufen += async (_, _) => await Sperren();
        tresor.ZustandGeaendert += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (tresor.Zustand != Tresorzustand.Gesperrt || Inhalt == sperre) return;
            sperre.Neu();
            Inhalt = sperre;
        });
    }

    public Dialogmodell Dialog { get; }
    public Abgleichsteuerung Synchronisierung => _haupt.Abgleich;
    public Autosperre Autosperre { get; }

    public bool Schmal { set => _haupt.Schmal = value; }

    public bool Offen => _tresor.Zustand == Tresorzustand.Offen;

    /// <summary>Eine andere App hat eine Datei übergeben. Ist der Tresor zu, wartet sie bis nach dem Entsperren.</summary>
    public async Task DateiEmpfangen(GewaehlteDatei datei)
    {
        _uebergeben = datei;
        if (Offen && Inhalt == _haupt) await UebergebeneDateiOeffnen();
        else _sperre.Hinweis = "Die Datei öffnet sich, sobald du entsperrt hast.";
    }

    private async Task UebergebeneDateiOeffnen()
    {
        if (_uebergeben is not { } datei) return;
        (_uebergeben, _sperre.Hinweis) = (null, null);
        await _haupt.DateiOeffnen(datei);
    }

    /// <summary>Auf der Sperrseite nicht: Dort ist der Tresor höchstens kurz offen, um ihn vom Gerät zu entfernen.</summary>
    public Task InDenHintergrund() => Inhalt == _haupt ? _haupt.Abgleich.Abgleichen(vonHand: false) : Task.CompletedTask;

    public Task Starten() => _sperre.BiometrieAnbieten();

    [RelayCommand]
    public Task Sperren()
    {
        if (_tresor.Zustand == Tresorzustand.Gesperrt || !_sperre.Sperrvorgang.IsCompleted) return _sperre.Sperrvorgang;
        // Wer sofort wieder entsperrt, wartet, bis das Schließen fertig ist.
        return _sperre.Sperrvorgang = AbgleichenUndSperren();
    }

    private async Task AbgleichenUndSperren()
    {
        // Zuerst verdecken, dann in Ruhe synchronisieren und schließen.
        Dialog.Zurueck();
        Dialog.Meldung = null;
        _sperre.Neu();
        Inhalt = _sperre;
        // Gesperrt wird immer, auch wenn das letzte Synchronisieren scheitert.
        try { await _haupt.Abgleich.Beenden(); }
        finally { await _tresor.Sperren(); }
    }

    /// <summary>Zurück-Taste von Android. False heißt: die App darf in den Hintergrund.</summary>
    public async Task<bool> Zurueck()
    {
        if (Dialog.Zurueck()) return true;
        if (!Synchronisierung.FensterOffen) return Inhalt == _sperre ? _sperre.Zurueck() : await _haupt.Zurueck();
        Synchronisierung.FensterSchliessen();
        return true;
    }

    /// <summary>Muss sofort entscheidbar sein, bevor die Zurück-Geste endet.</summary>
    public bool KannZurueck => Dialog.Offen || Synchronisierung.FensterOffen || (Inhalt == _sperre ? _sperre.IstAnlegen || _sperre.IstWiederherstellen || (_sperre.IstWillkommen && _sperre.HatTresore) : _haupt.Aktuell != _haupt.Leiste.FirstOrDefault() || _haupt.KannZurueck);
}
