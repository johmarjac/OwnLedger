using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace OwnLedger.Presentation.Grundlage;

/// <summary>Rückfragen und Meldungen. Beides liegt in der App selbst, Android kennt keine zusätzlichen Fenster.</summary>
public interface IDialoge
{
    /// <summary>Liefert die Nummer der gewählten Antwort oder null bei Abbruch.</summary>
    Task<int?> Waehlen(string titel, string text, params string[] antworten);

    Task<bool> Bestaetigen(string titel, string text, string ja);

    /// <summary>Fragt einen Text ab. Null bei Abbruch.</summary>
    Task<string?> Eingeben(string titel, string text, string ja, bool passwort = false, string vorgabe = "");

    /// <summary>Zeigt einen Hinweis, solange die Arbeit läuft. Abbrechen beendet sie mit einer <see cref="OperationCanceledException"/>.</summary>
    Task WaehrendDessen(string titel, string text, Func<CancellationToken, Task> arbeit);

    void Melden(string text, bool fehler = false);

    /// <summary>Meldung ohne Zutun des Benutzers. Sie verdrängt keinen Fehler, den er vielleicht noch liest, und hängt sich an eine andere Meldung an. Mit <paramref name="laeuft"/> bleibt sie bis zur nächsten stehen, null räumt den Platz.</summary>
    void Nebenbei(string? text, bool laeuft = false);
}

public sealed partial class Dialogmodell : ObservableObject, IDialoge
{
    private TaskCompletionSource<int?>? _antwort;
    private int _meldungsnummer;
    private bool _meldungNebenbei;

    [ObservableProperty] private bool _offen;
    [ObservableProperty] private string _titel = "";
    [ObservableProperty] private string _text = "";
    [ObservableProperty] private IReadOnlyList<Antwort> _antworten = [];
    [ObservableProperty] private bool _mitEingabe;
    [ObservableProperty] private bool _mitPasswort;
    [ObservableProperty] private string _eingabe = "";
    [ObservableProperty] private string? _meldung;
    [ObservableProperty] private bool _meldungIstFehler;

    public sealed record Antwort(string Text, bool Haupt, IRelayCommand Befehl);

    public async Task<int?> Waehlen(string titel, string text, params string[] antworten)
    {
        // Ein zweiter Dialog wartet, bis der erste beantwortet ist.
        while (_antwort is { } vorher) await vorher.Task;
        (Titel, Text) = (titel, text);
        Antworten = [.. antworten.Select((a, i) => new Antwort(a, i == 0, new RelayCommand(() => Schliessen(i))))];
        _antwort = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Offen = true;
        return await _antwort.Task;
    }

    public async Task<bool> Bestaetigen(string titel, string text, string ja) => await Waehlen(titel, text, ja) == 0;

    public async Task<string?> Eingeben(string titel, string text, string ja, bool passwort = false, string vorgabe = "")
    {
        while (_antwort is { } vorher) await vorher.Task;
        (Eingabe, MitEingabe, MitPasswort) = (vorgabe, !passwort, passwort);
        var antwort = await Waehlen(titel, text, ja);
        var eingabe = Eingabe;
        (Eingabe, MitEingabe, MitPasswort) = ("", false, false);
        return antwort == 0 ? eingabe : null;
    }

    public async Task WaehrendDessen(string titel, string text, Func<CancellationToken, Task> arbeit)
    {
        using var abbruch = new CancellationTokenSource();
        var dialog = Waehlen(titel, text);
        var laufend = arbeit(abbruch.Token);
        if (await Task.WhenAny(dialog, laufend) == laufend) Schliessen(null);
        else await abbruch.CancelAsync();
        await laufend;
    }

    public void Nebenbei(string? text, bool laeuft = false)
    {
        if (Meldung is not null && MeldungIstFehler) return;
        if (Meldung is { } andere && !_meldungNebenbei)
        {
            if (text is null || laeuft) return;
            text = andere + "\n" + text;
        }
        if (text is not null && !laeuft)
        {
            Melden(text);
            _meldungNebenbei = true;
        }
        else
        {
            _meldungNebenbei = true;
            _meldungsnummer++;
            (Meldung, MeldungIstFehler) = (text, false);
        }
    }

    public async void Melden(string text, bool fehler = false)
    {
        var nummer = ++_meldungsnummer;
        (Meldung, MeldungIstFehler, _meldungNebenbei) = (text, fehler, false);
        await Task.Delay(fehler ? 9000 : 4000);
        if (nummer == _meldungsnummer) Meldung = null;
    }

    [RelayCommand] private void Abbrechen() => Schliessen(null);
    [RelayCommand] private void MeldungSchliessen() => Meldung = null;

    /// <summary>Für die Zurück-Taste. Liefert false, wenn kein Dialog offen war.</summary>
    public bool Zurueck()
    {
        if (!Offen) return false;
        Schliessen(null);
        return true;
    }

    private void Schliessen(int? antwort)
    {
        var wartend = _antwort;
        (Offen, _antwort) = (false, null);
        wartend?.TrySetResult(antwort);
    }
}
