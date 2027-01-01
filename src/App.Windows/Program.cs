using Avalonia;
using OwnLedger.Application;
using OwnLedger.Infrastructure;
using OwnLedger.Presentation;
using OwnLedger.Security;
using OwnLedger.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace OwnLedger.App.Windows;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (Environment.ProcessPath is { } programm) _ = Task.Run(() => Programmtausch.Aufraeumen(programm));
        using var dienste = Verdrahten();
        AppBuilder.Configure(() => new Presentation.App(dienste)).UsePlatformDetect().WithInterFont().LogToTrace()
            .StartWithClassicDesktopLifetime(args);
    }

    private static ServiceProvider Verdrahten()
    {
        var dienste = new ServiceCollection();
        var ordner = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OwnLedger");
        dienste.AddSingleton(new Datenordner(ordner));
#if WINDOWS
        dienste.AddSingleton<IGeraet, WindowsGeraet>();
#endif
        dienste.AddApplication().AddInfrastructure().AddSecurity().AddStorage().AddPresentation();
        return dienste.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }
}
