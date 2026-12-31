using Avalonia;
using Buchhaltung.Application;
using Buchhaltung.Infrastructure;
using Buchhaltung.Presentation;
using Buchhaltung.Security;
using Buchhaltung.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Buchhaltung.App.Windows;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        using var dienste = Verdrahten();
        AppBuilder.Configure(() => new Presentation.App(dienste)).UsePlatformDetect().WithInterFont().LogToTrace()
            .StartWithClassicDesktopLifetime(args);
    }

    private static ServiceProvider Verdrahten()
    {
        var dienste = new ServiceCollection();
        var ordner = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Buchhaltung");
        dienste.AddSingleton(new Datenordner(ordner));
        dienste.AddApplication().AddInfrastructure().AddSecurity().AddStorage().AddPresentation();
        return dienste.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }
}
