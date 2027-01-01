using Android.App;
using Android.Content;
using Android.Content.PM;
using OwnLedger.Application;

namespace OwnLedger.App.Android;

/// <summary>Übergibt ein Update an das Installationsprogramm von Android. Das prüft noch einmal selbst, ob der Schlüssel zur installierten App passt.</summary>
[BroadcastReceiver(Exported = false)]
public sealed class Installation : BroadcastReceiver
{
    private const string Ergebnis = "de.ownledger.app.UPDATE";
    private static TaskCompletionSource? _laeuft;

    /// <summary>Kehrt nur zurück, wenn es scheitert. Gelingt es, beendet Android die App.</summary>
    public static async Task Starten(string datei)
    {
        var laeuft = _laeuft = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await Task.Run(() => Uebergeben(datei));
        await laeuft.Task;
    }

    private static void Uebergeben(string datei)
    {
        var umgebung = global::Android.App.Application.Context;
        var installer = umgebung.PackageManager!.PackageInstaller;
        // Reste eines abgebrochenen Versuchs belegen sonst Platz.
        foreach (var alt in installer.MySessions) installer.AbandonSession(alt.SessionId);
        var angaben = new PackageInstaller.SessionParams(PackageInstallMode.FullInstall);
        angaben.SetAppPackageName(umgebung.PackageName);
        if (OperatingSystem.IsAndroidVersionAtLeast(31)) angaben.SetRequireUserAction((int)PackageInstallUserAction.NotRequired);
        var nummer = installer.CreateSession(angaben);
        using var sitzung = installer.OpenSession(nummer);
        using (var quelle = File.OpenRead(datei))
        using (var ziel = sitzung.OpenWrite("ownledger", 0, quelle.Length))
        {
            quelle.CopyTo(ziel);
            sitzung.Fsync(ziel);
        }
        var antwort = new Intent(umgebung, typeof(Installation)).SetAction(Ergebnis).SetPackage(umgebung.PackageName);
        // Android trägt das Ergebnis in die Nachricht ein, deshalb muss sie veränderbar sein.
        var art = PendingIntentFlags.UpdateCurrent | (OperatingSystem.IsAndroidVersionAtLeast(31) ? PendingIntentFlags.Mutable : 0);
        sitzung.Commit(PendingIntent.GetBroadcast(umgebung, nummer, antwort, art)!.IntentSender);
    }

    public override void OnReceive(Context? context, Intent? intent)
    {
        var stand = (PackageInstallStatus)(intent?.GetIntExtra(PackageInstaller.ExtraStatus, (int)PackageInstallStatus.Failure) ?? (int)PackageInstallStatus.Failure);
        if (stand == PackageInstallStatus.Success) return;
        if (stand == PackageInstallStatus.PendingUserAction)
        {
            var frage = OperatingSystem.IsAndroidVersionAtLeast(33)
                ? intent!.GetParcelableExtra(Intent.ExtraIntent, Java.Lang.Class.FromType(typeof(Intent))) as Intent
                : intent!.GetParcelableExtra(Intent.ExtraIntent) as Intent;
            if (frage is not null && MainActivity.Aktuell is { } aktivitaet) aktivitaet.StartActivity(frage);
            else _laeuft?.TrySetException(new FachlicherFehler("Android konnte nicht nach der Installation fragen. Bitte versuche es noch einmal."));
            return;
        }
        Fehlerprotokoll.Vermerk($"Update: {stand}");
        _laeuft?.TrySetException(stand switch
        {
            PackageInstallStatus.FailureAborted => new OperationCanceledException(),
            PackageInstallStatus.FailureStorage => new FachlicherFehler("Für das Update ist nicht genug Speicher frei."),
            PackageInstallStatus.FailureConflict or PackageInstallStatus.FailureIncompatible => new FachlicherFehler("Das Update passt nicht zur installierten App."),
            _ => new FachlicherFehler("Android hat das Update nicht installiert."),
        });
    }
}
