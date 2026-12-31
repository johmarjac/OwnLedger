#if WINDOWS
using System.Security.Cryptography;
using Avalonia.Controls.ApplicationLifetimes;
using OwnLedger.Application;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Data.Pdf;
using Windows.Security.Credentials.UI;
using Windows.Storage.Streams;

namespace OwnLedger.App.Windows;

/// <summary>
/// Windows Hello fragt den Benutzer, der Schlüssel liegt mit DPAPI geschützt im Benutzerkonto.
/// Das schützt vor fremden Konten und einem ausgebauten Datenträger, nicht vor Schadsoftware im eigenen Konto.
/// </summary>
internal sealed class WindowsGeraet(Datenordner ordner) : IGeraet
{
    public string Name => Environment.MachineName;
    public bool HatKamera => false;
    public Task<byte[]?> FotoAufnehmen() => Task.FromResult<byte[]?>(null);

    public async Task<IReadOnlyList<byte[]>?> PdfAnzeigen(byte[] pdf, int hoechstensSeiten)
    {
        try
        {
            using var quelle = new InMemoryRandomAccessStream();
            await quelle.WriteAsync(pdf.AsBuffer());
            quelle.Seek(0);
            var dokument = await PdfDocument.LoadFromStreamAsync(quelle);
            var seiten = new List<byte[]>();
            for (uint nr = 0; nr < Math.Min(dokument.PageCount, (uint)hoechstensSeiten); nr++)
            {
                using var seite = dokument.GetPage(nr);
                using var bild = new InMemoryRandomAccessStream();
                await seite.RenderToStreamAsync(bild, new PdfPageRenderOptions { DestinationWidth = 1400 });
                using var lesen = bild.GetInputStreamAt(0).AsStreamForRead();
                using var ziel = new MemoryStream();
                await lesen.CopyToAsync(ziel);
                seiten.Add(ziel.ToArray());
            }
            return seiten;
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or ArgumentException) { return null; }
    }

    public async Task<string?> BiometrieHindernis() => await UserConsentVerifier.CheckAvailabilityAsync() switch
    {
        UserConsentVerifierAvailability.Available => null,
        UserConsentVerifierAvailability.NotConfiguredForUser => "Windows Hello ist noch nicht eingerichtet. Das geht in den Windows-Einstellungen unter „Anmeldeoptionen“.",
        UserConsentVerifierAvailability.DisabledByPolicy => "Windows Hello ist auf diesem PC durch eine Richtlinie abgeschaltet.",
        _ => "Windows Hello ist auf diesem PC nicht verfügbar.",
    };

    public bool HatSchluessel(Guid tresor) => File.Exists(Ablage(tresor));

    public async Task SchluesselHinterlegen(Guid tresor, byte[] schluessel)
    {
        if (!await Bestaetigt("OwnLedger mit Windows Hello öffnen")) throw new OperationCanceledException();
        var geschuetzt = ProtectedData.Protect(schluessel, tresor.ToByteArray(), DataProtectionScope.CurrentUser);
        await File.WriteAllBytesAsync(Ablage(tresor), geschuetzt);
    }

    public async Task<byte[]?> SchluesselHolen(Guid tresor)
    {
        if (!HatSchluessel(tresor) || !await Bestaetigt("OwnLedger entsperren")) return null;
        try
        {
            return ProtectedData.Unprotect(await File.ReadAllBytesAsync(Ablage(tresor)), tresor.ToByteArray(), DataProtectionScope.CurrentUser);
        }
        catch (CryptographicException)
        {
            SchluesselVergessen(tresor);
            throw new FachlicherFehler("Windows Hello muss neu eingerichtet werden. Bitte öffne den Tresor mit deinem Passwort.");
        }
    }

    public void SchluesselVergessen(Guid tresor) => File.Delete(Ablage(tresor));

    private string Ablage(Guid tresor) => Path.Combine(ordner.Pfad, $"hello-{tresor:N}.bin");

    private static async Task<bool> Bestaetigt(string text)
    {
        if (Avalonia.Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { } haupt } || haupt.TryGetPlatformHandle() is not { } fenster) return false;
        return await UserConsentVerifierInterop.RequestVerificationForWindowAsync(fenster.Handle, text) switch
        {
            UserConsentVerificationResult.Verified => true,
            UserConsentVerificationResult.Canceled => false,
            UserConsentVerificationResult.RetriesExhausted => throw new FachlicherFehler("Zu viele Versuche. Bitte nimm dein Passwort."),
            _ => throw new FachlicherFehler("Windows Hello ist gerade nicht verfügbar. Bitte nimm dein Passwort."),
        };
    }
}
#endif
