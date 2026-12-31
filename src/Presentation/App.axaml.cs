using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;

namespace Buchhaltung.Presentation;

public class App(IServiceProvider dienste) : Avalonia.Application
{
    public override void Initialize()
    {
        // Deutsche Schreibweise, unabhängig von der Systemsprache.
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        dienste.GetRequiredService<Designwahl>().Anwenden();
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new Window { Title = "Buchhaltung", Width = 1100, Height = 750, MinWidth = 360, MinHeight = 500, Content = NeueAnsicht() };
        else if (ApplicationLifetime is IActivityApplicationLifetime android)
            android.MainViewFactory = NeueAnsicht;
        base.OnFrameworkInitializationCompleted();
    }

    private HauptAnsicht NeueAnsicht() => new() { DataContext = dienste.GetRequiredService<HauptModell>() };
}
