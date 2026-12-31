using Avalonia.Styling;
using OwnLedger.Application;

namespace OwnLedger.Presentation.Einstellungen;

public enum Design { System, Hell, Dunkel }

/// <summary>Helles oder dunkles Design. Die Wahl gilt je Gerät und liegt deshalb nicht im Tresor.</summary>
public sealed class Designwahl(IGeraeteEinstellungen einstellungen)
{
    private const string Schluessel = "design";

    public Design Aktuell
    {
        get => Enum.TryParse<Design>(einstellungen.Lesen(Schluessel), out var design) && Enum.IsDefined(design) ? design : Design.System;
        set
        {
            einstellungen.Schreiben(Schluessel, value.ToString());
            Anwenden();
        }
    }

    public void Anwenden()
    {
        if (Avalonia.Application.Current is { } app)
            app.RequestedThemeVariant = Aktuell switch
            {
                Design.Hell => ThemeVariant.Light,
                Design.Dunkel => ThemeVariant.Dark,
                _ => ThemeVariant.Default,
            };
    }
}
