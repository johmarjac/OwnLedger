using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using OwnLedger.Application;
using OwnLedger.Application.Tresor;
using OwnLedger.Infrastructure;
using OwnLedger.Presentation;
using OwnLedger.Security;
using OwnLedger.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace OwnLedger.App.Android;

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
        dienste.AddSingleton<IGeraet, AndroidGeraet>();
        dienste.AddSingleton<ISpeicherortAnbieter, AndroidOrdnerAnbieter>();
        dienste.AddApplication().AddInfrastructure().AddSecurity().AddStorage().AddPresentation();
        return dienste.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }
}

[Activity(Theme = "@style/OwnLedger", MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.UiMode | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden)]
public class MainActivity : AvaloniaMainActivity
{
    private const int FotoAnfrage = 4711;
    private static TaskCompletionSource<bool>? _foto;

    public static MainActivity? Aktuell { get; private set; }

    protected override void OnCreate(global::Android.OS.Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Aktuell = this;
        // Keine Geschäftsdaten in der Übersicht der zuletzt benutzten Apps.
        if (OperatingSystem.IsAndroidVersionAtLeast(33)) SetRecentsScreenshotEnabled(false);
    }

    protected override void OnDestroy()
    {
        if (Aktuell == this) Aktuell = null;
        base.OnDestroy();
    }

    public Task<bool> KameraStarten(Intent absicht)
    {
        _foto?.TrySetResult(false);
        var foto = _foto = new(TaskCreationOptions.RunContinuationsAsynchronously);
        StartActivityForResult(absicht, FotoAnfrage);
        return foto.Task;
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode == FotoAnfrage) _foto?.TrySetResult(resultCode == Result.Ok);
        else base.OnActivityResult(requestCode, resultCode, data);
    }
}
