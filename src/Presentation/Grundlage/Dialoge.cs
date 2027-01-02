using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnLedger.Application.Tresor;

namespace OwnLedger.Presentation.Grundlage;

/// <summary>Rückfragen und Meldungen. Beides liegt in der App selbst, Android kennt keine zusätzlichen Fenster.</summary>
public interface IDialoge
{
    /// <summary>Liefert die Nummer der gewählten Antwort oder null bei Abbruch.</summary>
    Task<int?> Waehlen(string titel, string text, params string[] antworten);

    Task<bool> Bestaetigen(string titel, string text, string ja);

    /// <summary>Fragt einen Text ab. Null bei Abbruch.</summary>
    Task<string?> Eingeben(string titel, string text, string ja, bool passwort = false, string vorgabe = "");

    /// <summary>Fragt mehrere Angaben ab. Null bei Abbruch.</summary>
    Task<IReadOnlyDictionary<string, string>?> Ausfuellen(string titel, string text, IReadOnlyList<Anmeldefeld> felder, IReadOnlyDictionary<string, string> vorgaben, string ja, string? fehler = null);

    /// <summary>Zeigt einen Hinweis und den Fortschritt, solange die Arbeit läuft. Abbrechen beendet sie mit einer <see cref="OperationCanceledException"/>.</summary>
    Task WaehrendDessen(string titel, string text, Func<Uebertragung, Task> arbeit);

    void Melden(string text, bool fehler = false);

    /// <summary>Meldung ohne Zutun des Benutzers. Sie verdrängt keinen Fehler, den er vielleicht noch liest, und hängt sich an eine andere Meldung an. Mit <paramref name="laeuft"/> bleibt sie bis zur nächsten stehen, null räumt den Platz.</summary>
    void Nebenbei(string? text, bool laeuft = false);
}

/// <summary>Ein Feld in einem Dialog mit mehreren Angaben.</summary>
public sealed partial class Eingabefeld(Anmeldefeld feld, string wert) : ObservableObject
{
    [ObservableProperty] private string? _wert = wert;
    public Anmeldefeld Feld { get; } = feld;
    public bool IstText => !Feld.Geheim && !Feld.Schalter && !Feld.Mehrzeilig;
    public bool An { get => Wert == "ja"; set => Wert = value ? "ja" : ""; }
    public string Titel => Feld.Titel;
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
    [ObservableProperty] private IReadOnlyList<Eingabefeld> _felder = [];
    [ObservableProperty] private string? _fehler;
    [ObservableProperty] private string? _meldung;
    [ObservableProperty] private bool _meldungIstFehler;

    public Fortschrittsanzeige Fortschritt { get; } = new(TimeProvider.System);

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

    public async Task<IReadOnlyDictionary<string, string>?> Ausfuellen(string titel, string text, IReadOnlyList<Anmeldefeld> felder, IReadOnlyDictionary<string, string> vorgaben, string ja, string? fehler = null)
    {
        while (_antwort is { } vorher) await vorher.Task;
        var eingaben = felder.Select(f => new Eingabefeld(f, vorgaben.GetValueOrDefault(f.Schluessel) ?? "")).ToList();
        try
        {
            while (true)
            {
                (Felder, Fehler) = (eingaben, fehler);
                if (await Waehlen(titel, text, ja) != 0) return null;
                if (eingaben.FirstOrDefault(e => e.Feld.Pflicht && string.IsNullOrWhiteSpace(e.Wert)) is not { } leer) return eingaben.ToDictionary(e => e.Feld.Schluessel, e => e.Wert ?? "");
                fehler = $"Bitte fülle „{leer.Feld.Titel}“ aus.";
            }
        }
        finally { (Felder, Fehler) = ([], null); }
    }

    public async Task WaehrendDessen(string titel, string text, Func<Uebertragung, Task> arbeit)
    {
        var dialog = Waehlen(titel, text);
        var laufend = Fortschritt.Verfolgen(async u => { await arbeit(u); return 0; });
        if (await Task.WhenAny(dialog, laufend) == laufend) Schliessen(null);
        else Fortschritt.Abbrechen();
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
