using System.Globalization;
using Avalonia.Threading;
using OwnLedger.Application;

namespace OwnLedger.Presentation.Einstellungen;

/// <summary>Sperrt nach einer Zeit ohne Eingabe. Zählt auch die Zeit im Hintergrund.</summary>
public sealed class Autosperre
{
    private const string Schluessel = "autosperre.minuten";
    public const int Standard = 5;

    private readonly IGeraeteEinstellungen _einstellungen;
    private readonly TimeProvider _uhr;
    private DateTimeOffset _zuletzt;

    public Autosperre(IGeraeteEinstellungen einstellungen, TimeProvider uhr)
    {
        (_einstellungen, _uhr, _zuletzt) = (einstellungen, uhr, uhr.GetUtcNow());
        new DispatcherTimer(TimeSpan.FromSeconds(10), DispatcherPriority.Background, (_, _) => Pruefen()).Start();
    }

    public event EventHandler? Abgelaufen;

    /// <summary>Minuten bis zum Sperren, 0 schaltet die Funktion ab.</summary>
    public int Minuten
    {
        get => int.TryParse(_einstellungen.Lesen(Schluessel), CultureInfo.InvariantCulture, out var m) && m is >= 0 and <= 240 ? m : Standard;
        set => _einstellungen.Schreiben(Schluessel, value.ToString(CultureInfo.InvariantCulture));
    }

    public void Aktivitaet() => _zuletzt = _uhr.GetUtcNow();

    /// <summary>Liefert true, wenn die Zeit abgelaufen war.</summary>
    public bool Pruefen()
    {
        if (Minuten == 0 || _uhr.GetUtcNow() - _zuletzt < TimeSpan.FromMinutes(Minuten)) return false;
        Aktivitaet();
        Abgelaufen?.Invoke(this, EventArgs.Empty);
        return true;
    }
}
