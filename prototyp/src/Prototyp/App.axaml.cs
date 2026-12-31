using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Prototyp.Ansicht;
using Prototyp.Dienste;

namespace Prototyp;

public class App : Application
{
    /// <summary>Wird vom jeweiligen Startprojekt gesetzt, bevor die Oberfläche entsteht.</summary>
    public static IGeraet Geraet { get; set; } = null!;

    public override void Initialize()
    {
        // Deutsche Schreibweise, unabhängig von der Systemsprache.
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.CurrentCulture = Geld.Deutsch;
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new Window { Title = "Prototyp Buchhaltung", Width = 1100, Height = 750, MinWidth = 360, MinHeight = 500, Content = NeueAnsicht() };
        else if (ApplicationLifetime is IActivityApplicationLifetime android)
            android.MainViewFactory = NeueAnsicht;
        base.OnFrameworkInitializationCompleted();
    }

    private static HauptAnsicht NeueAnsicht()
    {
        var modell = new HauptModell(Geraet);
        modell.DesignAnwenden();
        return new() { DataContext = modell };
    }
}
