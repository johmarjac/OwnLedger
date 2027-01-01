using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using OwnLedger.Application;
using OwnLedger.Presentation.Einstellungen;
using OwnLedger.Presentation.Grundlage;

namespace OwnLedger.Presentation;

public class App(IServiceProvider dienste) : Avalonia.Application
{
    /// <summary>Verbindet Dateiauswahl und Zwischenablage mit dem gerade sichtbaren Fenster.</summary>
    internal static Fensterdienst? Fensterdienst { get; private set; }

    public override void Initialize()
    {
        // Deutsche Schreibweise, unabhängig von der Systemsprache.
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var protokoll = dienste.GetRequiredService<Fehlerprotokoll>();
        Trace.Listeners.Add(protokoll);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception fehler) Fehlerprotokoll.Fehler("Absturz", fehler); };
        Fehlerprotokoll.Vermerk("Start");
        Fensterdienst = dienste.GetRequiredService<Fensterdienst>();
        dienste.GetRequiredService<IGeraeteEinstellungen>().Schreiben("geraet.name", dienste.GetRequiredService<IGeraet>().Name);
        dienste.GetRequiredService<Designwahl>().Anwenden();
        // Letztes Netz: Ein übersehener Fehler in der Oberfläche soll sichtbar sein, aber nicht die Eingaben kosten.
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Fehlerprotokoll.Fehler("Oberfläche", e.Exception);
            dienste.GetRequiredService<IDialoge>().Melden($"Hier ist ein Fehler aufgetreten ({e.Exception.GetType().Name}). Näheres steht in den Einstellungen unter „Fehlerprotokoll“.", fehler: true);
            e.Handled = true;
        };
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var fenster = new Window { Title = Programmversion.Voll, Width = 1100, Height = 750, MinWidth = 360, MinHeight = 500, Content = NeueAnsicht() };
            fenster.Closing += VorDemSchliessen;
            desktop.MainWindow = fenster;
            dienste.GetRequiredService<Updatesteuerung>().Beenden = () => desktop.Shutdown();
        }
        else if (ApplicationLifetime is IActivityApplicationLifetime android)
            android.MainViewFactory = NeueAnsicht;
        if (ApplicationLifetime is IControlledApplicationLifetime ende)
            ende.Exit += (_, _) =>
            {
                dienste.GetRequiredService<Updatesteuerung>().BeimBeenden();
                Trace.Listeners.Remove(protokoll);
                (dienste as IDisposable)?.Dispose();
            };
        // Android darf die App im Hintergrund jederzeit beenden, deshalb vorher noch abgleichen.
        if (this.TryGetFeature<IActivatableLifetime>() is { } lebenslauf)
        {
            lebenslauf.Deactivated += async (_, e) => { if (e.Kind == ActivationKind.Background) await dienste.GetRequiredService<WurzelModell>().InDenHintergrund(); };
            lebenslauf.Activated += (_, e) => { if (e.Kind == ActivationKind.Background) dienste.GetRequiredService<Autosperre>().Pruefen(); };
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Nimmt eine Datei an, die eine andere App mit OwnLedger öffnet oder teilt.</summary>
    public void DateiEmpfangen(string name, byte[] inhalt) => Dispatcher.UIThread.Post(async () => await dienste.GetRequiredService<WurzelModell>().DateiEmpfangen(new(name, inhalt)));

    public void Hinweisen(string text) => Dispatcher.UIThread.Post(() => dienste.GetRequiredService<IDialoge>().Melden(text, fehler: true));

    /// <summary>Beim Schließen noch einmal abgleichen und sperren, aber nicht ewig darauf warten.</summary>
    private async void VorDemSchliessen(object? s, WindowClosingEventArgs e)
    {
        var modell = dienste.GetRequiredService<WurzelModell>();
        if (e.CloseReason == WindowCloseReason.OSShutdown || !modell.Offen) return;
        e.Cancel = true;
        await Task.WhenAny(modell.Sperren(), Task.Delay(TimeSpan.FromSeconds(20)));
        var fenster = (Window)s!;
        fenster.Closing -= VorDemSchliessen;
        fenster.Close();
    }

    private WurzelAnsicht NeueAnsicht()
    {
        var modell = dienste.GetRequiredService<WurzelModell>();
        var ansicht = new WurzelAnsicht { DataContext = modell };
        ansicht.Loaded += Starten;
        return ansicht;

        async void Starten(object? s, Avalonia.Interactivity.RoutedEventArgs e)
        {
            ansicht.Loaded -= Starten;
            await modell.Starten();
        }
    }
}
