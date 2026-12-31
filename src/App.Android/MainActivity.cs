using Android.App;
using Android.Content.PM;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using Buchhaltung.Application;
using Buchhaltung.Infrastructure;
using Buchhaltung.Presentation;
using Buchhaltung.Security;
using Buchhaltung.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Buchhaltung.App.Android;

[Application]
public class Anwendung(nint handle, JniHandleOwnership eigentum) : AvaloniaAndroidApplication<Oberflaeche>(handle, eigentum)
{
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder) => base.CustomizeAppBuilder(builder).WithInterFont();
}

/// <summary>Avalonia verlangt auf Android einen parameterlosen Konstruktor, deshalb wird hier verdrahtet.</summary>
public class Oberflaeche() : Presentation.App(Verdrahten())
{
    private static ServiceProvider Verdrahten()
    {
        var dienste = new ServiceCollection();
        dienste.AddSingleton(new Datenordner(global::Android.App.Application.Context.FilesDir!.AbsolutePath));
        dienste.AddApplication().AddInfrastructure().AddSecurity().AddStorage().AddPresentation();
        return dienste.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }
}

[Activity(Theme = "@style/Buchhaltung", MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.UiMode | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden)]
public class MainActivity : AvaloniaMainActivity;
