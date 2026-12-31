using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OwnLedger.Application;
using OwnLedger.Infrastructure;
using OwnLedger.Presentation;
using OwnLedger.Presentation.Einstellungen;
using OwnLedger.Presentation.Grundlage;
using OwnLedger.Presentation.Navigation;
using OwnLedger.Presentation.Sperre;
using OwnLedger.Presentation.Tests;
using OwnLedger.Security;
using OwnLedger.Storage;
using Microsoft.Extensions.DependencyInjection;

[assembly: AvaloniaTestApplication(typeof(Testaufbau))]

namespace OwnLedger.Presentation.Tests;

public static class Testaufbau
{
    public static ServiceProvider Verdrahten(params ISeite[] weitere) => Verdrahten(null, weitere);

    public static ServiceProvider Verdrahten(Action<IServiceCollection>? eigene, params ISeite[] weitere)
    {
        var dienste = new ServiceCollection();
        dienste.AddSingleton(new Datenordner(Directory.CreateTempSubdirectory("ownledger").FullName));
        eigene?.Invoke(dienste);
        dienste.AddApplication().AddInfrastructure().AddSecurity(new Argon2Aufwand(64, 1)).AddStorage().AddPresentation();
        if (weitere.Length > 0)
        {
            // Navigationstests arbeiten nur mit ihren eigenen Seiten und den Einstellungen.
            foreach (var d in dienste.Where(d => d.ServiceType == typeof(ISeite) && d.ImplementationType != typeof(EinstellungenSeite)).ToList()) dienste.Remove(d);
        }
        foreach (var seite in weitere) dienste.AddSingleton(seite);
        if (weitere.Length > 0) dienste.AddSingleton<IModul>(new TestModul());
        return dienste.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure(() => new App(Verdrahten())).UseSkia().WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    private sealed class TestModul : IModul
    {
        public string Id => "test";
        public string Name => "Test";
        public bool IstKern => false;
    }
}

