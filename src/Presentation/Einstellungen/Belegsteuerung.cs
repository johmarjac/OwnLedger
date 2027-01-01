using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using OwnLedger.Application;
using OwnLedger.Application.Buchen;
using OwnLedger.Application.Tresor;

namespace OwnLedger.Presentation.Einstellungen;

/// <summary>
/// Entscheidet, welche Belege auf diesem Gerät liegen: alle, oder nur die zuletzt benutzten.
/// Lädt und löscht nach dem Synchronisieren im Hintergrund.
/// </summary>
public sealed partial class Belegsteuerung : ObservableObject
{
    private const string Schluessel = "belege.tage";

    private readonly ITresordienst _tresor;
    private readonly IGeraeteEinstellungen _einstellungen;
    private readonly IGeraet _geraet;
    private readonly IBelegtexte _texte;
    private CancellationTokenSource? _abbruch;
    private bool _nochmal, _gleich;

    [ObservableProperty] private string _status = "";

    public Belegsteuerung(ITresordienst tresor, IGeraeteEinstellungen einstellungen, IGeraet geraet, IBelegtexte texte)
    {
        (_tresor, _einstellungen, _geraet, _texte) = (tresor, einstellungen, geraet, texte);
        tresor.ZustandGeaendert += (_, _) => { if (tresor.Zustand != Tresorzustand.Offen) _abbruch?.Cancel(); };
    }

    /// <summary>Nach so vielen Tagen ohne Nutzung verschwindet ein Beleg vom Gerät. 0 behält und lädt alle.</summary>
    public int Tage
    {
        get => int.TryParse(_einstellungen.Lesen(Schluessel), NumberStyles.None, CultureInfo.InvariantCulture, out var tage) ? tage : _geraet.BelegeFreigebenNach;
        set => _einstellungen.Schreiben(Schluessel, value.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Endet, wenn alles geladen und aufgeräumt ist. Störungen bleiben still, das nächste Synchronisieren versucht es wieder.</summary>
    /// <param name="gleich">Auch aufräumen, wenn es heute schon geschehen ist.</param>
    public async Task Pflegen(bool gleich = false)
    {
        _gleich |= gleich;
        if (_abbruch is not null)
        {
            _nochmal = true;
            // Eine neue Wahl soll nicht warten, bis die alte fertig ist.
            if (gleich) _abbruch.Cancel();
            return;
        }
        do
        {
            _nochmal = false;
            if (_tresor.Zustand != Tresorzustand.Offen) break;
            using var abbruch = _abbruch = new();
            var (tage, sofort) = (Tage, _gleich);
            _gleich = false;
            try
            {
                var fortschritt = new Progress<(int Fertig, int Gesamt)>(f => { if (!abbruch.IsCancellationRequested) Status = $"Belege werden geladen: {f.Fertig:N0} von {f.Gesamt:N0}"; });
                if (await Task.Run(() => _tresor.BelegePflegen(tage == 0 ? null : tage, sofort, fortschritt, abbruch.Token)) > 0) _ = _texte.Erschliessen();
            }
            catch (OperationCanceledException) { }
            catch (InvalidOperationException) when (_tresor.Zustand != Tresorzustand.Offen) { }
            catch (Exception e) { Fehlerprotokoll.Fehler("Belege", e); }
            finally { _abbruch = null; }
        } while (_nochmal);
        await Zaehlen();
    }

    public async Task Zaehlen()
    {
        try
        {
            if (_tresor.Zustand != Tresorzustand.Offen || _abbruch is not null) return;
            var stand = await Task.Run(_tresor.Belegbestand);
            Status = stand.Gesamt == 0 ? "" : $"{stand.Vorhanden:N0} von {stand.Gesamt:N0} Belegen auf diesem Gerät, {stand.Bytes / 1_000_000.0:N1} MB.";
        }
        catch (InvalidOperationException) when (_tresor.Zustand != Tresorzustand.Offen) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Fehlerprotokoll.Fehler("Belege", e); }
    }
}
