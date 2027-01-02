using CommunityToolkit.Mvvm.ComponentModel;
using OwnLedger.Application;
using OwnLedger.Application.Tresor;
using OwnLedger.Presentation.Grundlage;

namespace OwnLedger.Presentation.Einstellungen;

/// <summary>
/// Sucht einmal am Tag nach einer neuen Version. Unter Windows wird sie im Hintergrund geladen und beim Beenden eingesetzt,
/// auf Android fragt die App vorher, weil der Download dort Datenvolumen kosten kann.
/// </summary>
public sealed partial class Updatesteuerung(IUpdates updates, IGeraet geraet, IGeraeteEinstellungen einstellungen, IDialoge dialoge, TimeProvider uhr) : ObservableObject
{
    private const string Schalter = "updates", Zuletzt = "updates.zuletzt";
    private static readonly Version Jetzige = Version.Parse(Programmversion.Nummer);

    private Update? _gefunden;
    private string? _bereit;
    private bool _laeuft;

    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _verfuegbar;

    public bool Moeglich => updates.Moeglich;

    public bool Automatisch
    {
        get => einstellungen.Lesen(Schalter) != "aus";
        set => einstellungen.Schreiben(Schalter, value ? "an" : "aus");
    }

    /// <summary>Sperrt den Tresor, bevor die App für das Update endet. False, wenn der Benutzer ungespeicherte Eingaben behalten will.</summary>
    public Func<Task<bool>>? Vorbereiten { get; set; }

    /// <summary>Beendet die App, nachdem die neue Version gestartet ist.</summary>
    public Action? Beenden { get; set; }

    /// <summary>Nach dem Entsperren, höchstens einmal am Tag. Störungen bleiben still, morgen klappt es vielleicht.</summary>
    public async Task Beginnen()
    {
        if (!Moeglich || !Automatisch || _laeuft) return;
        var jetzt = uhr.GetUtcNow();
        if (DateTimeOffset.TryParse(einstellungen.Lesen(Zuletzt), System.Globalization.CultureInfo.InvariantCulture, out var vorher) && jetzt - vorher < TimeSpan.FromHours(20) && jetzt >= vorher) return;
        try
        {
            einstellungen.Schreiben(Zuletzt, jetzt.ToString("o", System.Globalization.CultureInfo.InvariantCulture));
            if (await Suchen() is not { } update) return;
            if (geraet.UpdateBeimBeenden)
            {
                await Laden(update);
                dialoge.Nebenbei($"OwnLedger {update.Nummer} ist geladen und wird beim Beenden installiert.");
            }
            else if (await dialoge.Waehlen($"OwnLedger {update.Nummer} ist da", $"Du hast Version {Programmversion.Nummer}. Der Download hat {Groesse(update)}.", "Jetzt installieren", "Später") == 0) await Installieren();
        }
        catch (OperationCanceledException) { }
        catch (FachlicherFehler e) { dialoge.Melden(e.Message, fehler: true); }
        catch (Exception e) { Fehlerprotokoll.Fehler("Update-Suche", e); }
    }

    public async Task<Update?> Suchen()
    {
        if (_laeuft) return _gefunden;
        _laeuft = true;
        Status = "Suche nach Updates …";
        try
        {
            _gefunden = await updates.Suchen(Jetzige);
            Verfuegbar = _gefunden is not null;
            // Was noch daliegt, ist inzwischen installiert.
            if (_gefunden is null) updates.Aufraeumen();
            Status = _gefunden is null ? "Du hast die neueste Version." : $"Version {_gefunden.Nummer} ist verfügbar ({Groesse(_gefunden)}).";
            return _gefunden;
        }
        catch { Status = "Die Suche hat nicht geklappt. Bist du mit dem Internet verbunden?"; throw; }
        finally { _laeuft = false; }
    }

    private async Task<string> Laden(Update update, Uebertragung? uebertragung = null)
    {
        _bereit = await Task.Run(() => updates.Laden(update, uebertragung?.Abbruch ?? default, uebertragung));
        if (geraet.UpdateBeimBeenden) Status = $"Version {update.Nummer} ist geladen und wird beim Beenden installiert.";
        return _bereit;
    }

    public async Task Installieren()
    {
        if (_gefunden is not { } update) return;
        if (!await geraet.UpdateErlauben()) throw new FachlicherFehler("Ohne die Erlaubnis „Unbekannte Apps installieren“ kann sich OwnLedger nicht aktualisieren.");
        var datei = "";
        await dialoge.WaehrendDessen($"OwnLedger {update.Nummer} wird geladen", $"{Groesse(update)}. Du kannst jederzeit abbrechen.", async u => datei = await Laden(update, u));
        if (Vorbereiten is { } vorbereiten && !await vorbereiten()) return;
        await geraet.UpdateInstallieren(datei, neuStarten: true);
        _bereit = null;
        Beenden?.Invoke();
    }

    /// <summary>Setzt ein geladenes Update ein, während das Programm endet.</summary>
    public void BeimBeenden()
    {
        if (_bereit is not { } datei || !geraet.UpdateBeimBeenden) return;
        try { geraet.UpdateInstallieren(datei, neuStarten: false).GetAwaiter().GetResult(); }
        catch (Exception e) { Fehlerprotokoll.Fehler("Update beim Beenden", e); }
    }

    private static string Groesse(Update update) => $"{Math.Max(1, update.Groesse / 1_000_000):N0} MB";
}
