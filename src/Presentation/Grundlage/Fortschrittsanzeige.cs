using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnLedger.Application.Tresor;

namespace OwnLedger.Presentation.Grundlage;

/// <summary>Zeigt, wie weit eine Übertragung ist und wie lange sie etwa noch dauert, und bricht sie auf Wunsch ab.</summary>
public sealed partial class Fortschrittsanzeige(TimeProvider uhr) : ObservableObject
{
    private static readonly TimeSpan Takt = TimeSpan.FromMilliseconds(250);
    /// <summary>Vorher schwankt die Schätzung zu stark.</summary>
    private static readonly TimeSpan Anlauf = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan Rueckblick = TimeSpan.FromSeconds(60);

    private readonly Queue<(DateTimeOffset Zeit, double Erledigt)> _verlauf = [];
    private CancellationTokenSource? _abbruch;
    private int _abschnitt;

    /// <summary>Auch bevor das erste Byte fließt.</summary>
    [ObservableProperty] private bool _laeuft;
    [ObservableProperty] private bool _wirdAbgebrochen;
    [ObservableProperty] private string _text = "";
    [ObservableProperty] private string _rest = "";
    [ObservableProperty] private double _prozent;
    [ObservableProperty] private bool _unbestimmt = true;

    public async Task<T> Verfolgen<T>(Func<Uebertragung, Task<T>> arbeit, CancellationToken abbruch = default)
    {
        using var quelle = _abbruch = CancellationTokenSource.CreateLinkedTokenSource(abbruch);
        var uebertragung = new Uebertragung(quelle.Token);
        Leeren();
        Laeuft = true;
        var timer = new DispatcherTimer(Takt, DispatcherPriority.Background, (_, _) => Zeigen(uebertragung.Stand));
        timer.Start();
        try { return await arbeit(uebertragung); }
        finally
        {
            timer.Stop();
            _abbruch = null;
            Laeuft = false;
            Leeren();
        }
    }

    [RelayCommand]
    public void Abbrechen()
    {
        if (_abbruch is not { } abbruch) return;
        WirdAbgebrochen = true;
        abbruch.Cancel();
    }

    private void Leeren()
    {
        _verlauf.Clear();
        (_abschnitt, Text, Rest, Prozent, Unbestimmt, WirdAbgebrochen) = (0, "", "", 0, true, false);
    }

    internal void Zeigen(Uebertragungsstand? stand)
    {
        if (stand is null) return;
        if (stand.Abschnitt != _abschnitt)
        {
            _verlauf.Clear();
            (_abschnitt, Rest) = (stand.Abschnitt, "");
        }
        var bytes = Math.Min(stand.Bytes, stand.GesamtBytes);
        var (erledigt, gesamt) = stand.GesamtBytes > 0 ? ((double)bytes, (double)stand.GesamtBytes) : (stand.Fertig, stand.Gesamt);
        Unbestimmt = gesamt <= 0;
        Prozent = gesamt > 0 ? 100 * erledigt / gesamt : 0;
        var teile = new List<string>();
        if (stand.Gesamt > 0) teile.Add($"{stand.Fertig:N0} von {stand.Gesamt:N0}");
        if (stand.GesamtBytes > 0) teile.Add(Menge(bytes, stand.GesamtBytes));
        Text = stand.Was + (teile.Count == 0 ? " …" : ": " + string.Join(", ", teile));

        var jetzt = uhr.GetUtcNow();
        _verlauf.Enqueue((jetzt, erledigt));
        while (_verlauf.Count > 2 && jetzt - _verlauf.Peek().Zeit > Rueckblick) _verlauf.Dequeue();
        var (seit, anfang) = _verlauf.Peek();
        if (gesamt > 0 && jetzt - seit >= Anlauf && erledigt > anfang)
            Rest = Dauer(TimeSpan.FromSeconds((gesamt - erledigt) * (jetzt - seit).TotalSeconds / (erledigt - anfang)));
    }

    private static string Menge(long bytes, long gesamt) => gesamt >= 1_000_000
        ? string.Create(CultureInfo.GetCultureInfo("de-DE"), $"{bytes / 1e6:N1} von {gesamt / 1e6:N1} MB")
        : string.Create(CultureInfo.GetCultureInfo("de-DE"), $"{bytes / 1e3:N0} von {gesamt / 1e3:N0} KB");

    private static string Dauer(TimeSpan rest) => rest.TotalMinutes switch
    {
        < 1 => "noch weniger als 1 Minute",
        < 1.5 => "noch etwa 1 Minute",
        < 59.5 => $"noch etwa {rest.TotalMinutes:0} Minuten",
        < 24 * 60 => $"noch etwa {(int)rest.TotalHours} Std. {rest.Minutes} Min.",
        _ => "noch mehr als ein Tag",
    };
}
