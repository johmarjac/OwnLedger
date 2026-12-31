using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;

namespace Prototyp.Android;

[Application]
public class Anwendung(nint handle, JniHandleOwnership eigentum) : AvaloniaAndroidApplication<App>(handle, eigentum)
{
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        App.Geraet = new AndroidGeraet();
        return base.CustomizeAppBuilder(builder).WithInterFont();
    }
}

[Activity(Theme = "@style/Prototyp", MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTask,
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
    }

    protected override void OnDestroy()
    {
        if (Aktuell == this) Aktuell = null;
        base.OnDestroy();
    }

    public Task<bool> KameraStarten(Intent absicht)
    {
        _foto?.TrySetResult(false);
        _foto = new(TaskCreationOptions.RunContinuationsAsynchronously);
        StartActivityForResult(absicht, FotoAnfrage);
        return _foto.Task;
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode == FotoAnfrage) _foto?.TrySetResult(resultCode == Result.Ok);
        else base.OnActivityResult(requestCode, resultCode, data);
    }
}
