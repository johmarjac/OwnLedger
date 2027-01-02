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
        dienste.AddSingleton<IOrdnerAnbieter, AndroidOrdnerAnbieter>();
        dienste.AddApplication().AddInfrastructure().AddSecurity().AddStorage().AddPresentation();
        return dienste.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }
}

[Activity(Theme = "@style/OwnLedger", MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.UiMode | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden)]
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable], DataScheme = "de.ownledger.app", DataHost = "anmeldung")]
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault], DataSchemes = ["content"], DataMimeTypes = [Csv, CsvAlt, CsvApp, Excel, ExcelAlt, Xml, XmlApp], Label = "Kontoauszug einlesen")]
[IntentFilter([Intent.ActionSend], Categories = [Intent.CategoryDefault], DataMimeTypes = [Csv, CsvAlt, CsvApp, Excel, ExcelAlt, Xml, XmlApp], Label = "Kontoauszug einlesen")]
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault], DataSchemes = ["content"], DataMimeTypes = [Pdf], Label = "Kontoauszug oder Beleg")]
[IntentFilter([Intent.ActionSend], Categories = [Intent.CategoryDefault], DataMimeTypes = [Pdf], Label = "Kontoauszug oder Beleg")]
public class MainActivity : AvaloniaMainActivity
{
    /// <summary>Hierhin schickt der Browser nach der Anmeldung zurück. Steht genauso in der Registrierung bei Microsoft.</summary>
    public const string Rueckadresse = "de.ownledger.app://anmeldung";

    private const string Csv = "text/csv", CsvAlt = "text/comma-separated-values", CsvApp = "application/csv", Xml = "text/xml", XmlApp = "application/xml",
        Excel = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", ExcelAlt = "application/vnd.ms-excel", Pdf = "application/pdf";

    private const int FotoAnfrage = 4711, ErlaubnisAnfrage = 4712, FrageAnfrage = 4713;
    private static TaskCompletionSource? _erlaubnis;
    private static TaskCompletionSource<Uri>? _rueckkehr;
    private static TaskCompletionSource<bool>? _foto;
    private static TaskCompletionSource<Intent?>? _frage;

    public static MainActivity? Aktuell { get; private set; }

    protected override void OnCreate(global::Android.OS.Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Aktuell = this;
        // Nach einem Neustart aus der App-Übersicht käme dieselbe Datei sonst noch einmal.
        if (savedInstanceState is null && Intent is { } absicht && !absicht.Flags.HasFlag(ActivityFlags.LaunchedFromHistory)) DateiAnnehmen(absicht);
        // Keine Geschäftsdaten in der Übersicht der zuletzt benutzten Apps.
        if (OperatingSystem.IsAndroidVersionAtLeast(33)) SetRecentsScreenshotEnabled(false);
    }

    protected override void OnDestroy()
    {
        if (Aktuell == this) Aktuell = null;
        base.OnDestroy();
    }

    public static async Task<Uri> AufRueckkehrWarten(CancellationToken abbruch)
    {
        _rueckkehr?.TrySetCanceled();
        var rueckkehr = _rueckkehr = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var _ = abbruch.Register(() => rueckkehr.TrySetCanceled());
        return await rueckkehr.Task;
    }

    protected override void OnNewIntent(Intent? intent)
    {
        if (intent?.Action == Intent.ActionView && intent.DataString is { } adresse && adresse.StartsWith(Rueckadresse, StringComparison.Ordinal)) _rueckkehr?.TrySetResult(new Uri(adresse));
        else if (intent is null || !DateiAnnehmen(intent)) base.OnNewIntent(intent);
    }

    /// <summary>Liest eine Datei, die eine andere App zum Öffnen oder Teilen übergibt. Die Leseerlaubnis gilt nur kurz, deshalb sofort.</summary>
    private bool DateiAnnehmen(Intent absicht)
    {
        if (absicht.Action is not (Intent.ActionView or Intent.ActionSend)) return false;
        var adresse = absicht.Action == Intent.ActionView ? absicht.Data : absicht.ClipData is { ItemCount: > 0 } clip && clip.GetItemAt(0)?.Uri is { } geteilt ? geteilt : Beigelegt(absicht);
        // Nur freigegebene Inhalte, nie Dateipfade: Sonst könnte eine fremde App auf eigene Dateien von OwnLedger zeigen.
        if (adresse?.Scheme != ContentResolver.SchemeContent || Avalonia.Application.Current is not Presentation.App app) return false;
        _ = Task.Run(async () =>
        {
            try
            {
                await using var quelle = ContentResolver!.OpenInputStream(adresse) ?? throw new System.IO.IOException();
                using var ziel = new System.IO.MemoryStream();
                var puffer = new byte[81920];
                for (int n; (n = await quelle.ReadAsync(puffer)) > 0;)
                {
                    if (ziel.Length + n > Presentation.Grundlage.Fensterdienst.HoechstgroesseMb * 1024L * 1024) { app.Hinweisen("Die übergebene Datei ist zu groß."); return; }
                    ziel.Write(puffer, 0, n);
                }
                app.DateiEmpfangen(Dateiname(adresse) ?? "Geteilte Datei", ziel.ToArray());
            }
            catch (Exception e)
            {
                Fehlerprotokoll.Fehler("Übergebene Datei", e);
                app.Hinweisen("Die übergebene Datei ließ sich nicht lesen.");
            }
        });
        return true;
    }

    private string? Dateiname(global::Android.Net.Uri adresse)
    {
        try
        {
            using var zeiger = ContentResolver!.Query(adresse, [global::Android.Provider.IOpenableColumns.DisplayName], null, null, null);
            return zeiger?.MoveToFirst() == true && zeiger.GetString(0) is { Length: > 0 } name ? name : null;
        }
        // Der Name ist nur Beiwerk, und fremde Apps antworten hier mit allem Möglichen.
        catch (Exception) { return null; }
    }

    private static global::Android.Net.Uri? Beigelegt(Intent absicht) => OperatingSystem.IsAndroidVersionAtLeast(33)
        ? absicht.GetParcelableExtra(Intent.ExtraStream, Java.Lang.Class.FromType(typeof(global::Android.Net.Uri))) as global::Android.Net.Uri
        : absicht.GetParcelableExtra(Intent.ExtraStream) as global::Android.Net.Uri;

    /// <summary>Öffnet die Systemseite „Unbekannte Apps installieren“ und wartet auf die Rückkehr.</summary>
    public Task ErlaubnisFragen()
    {
        _erlaubnis?.TrySetResult();
        var erlaubnis = _erlaubnis = new(TaskCreationOptions.RunContinuationsAsynchronously);
        StartActivityForResult(new Intent(global::Android.Provider.Settings.ActionManageUnknownAppSources, global::Android.Net.Uri.Parse("package:" + PackageName)), ErlaubnisAnfrage);
        return erlaubnis.Task;
    }

    public Task<bool> KameraStarten(Intent absicht)
    {
        _foto?.TrySetResult(false);
        var foto = _foto = new(TaskCreationOptions.RunContinuationsAsynchronously);
        StartActivityForResult(absicht, FotoAnfrage);
        return foto.Task;
    }

    /// <summary>Zeigt eine Auswahl des Systems. Null, wenn der Benutzer ablehnt.</summary>
    public async Task<Intent?> Fragen(Intent absicht, CancellationToken abbruch)
    {
        _frage?.TrySetCanceled();
        var frage = _frage = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var _ = abbruch.Register(() => frage.TrySetCanceled());
        StartActivityForResult(absicht, FrageAnfrage);
        return await frage.Task;
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode == FotoAnfrage) _foto?.TrySetResult(resultCode == Result.Ok);
        else if (requestCode == FrageAnfrage) _frage?.TrySetResult(resultCode == Result.Ok ? data : null);
        else if (requestCode == ErlaubnisAnfrage) _erlaubnis?.TrySetResult();
        else base.OnActivityResult(requestCode, resultCode, data);
    }
}
