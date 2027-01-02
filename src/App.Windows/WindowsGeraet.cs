#if WINDOWS
using System.Security.Cryptography;
using Avalonia.Controls.ApplicationLifetimes;
using OwnLedger.Application;
using OwnLedger.Storage;
using OwnLedger.Storage.Cloud;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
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

    // Deutsch, wenn es installiert ist, sonst die Sprachen des Benutzers.
    private static OcrEngine? Leser => OcrEngine.TryCreateFromLanguage(new global::Windows.Globalization.Language("de")) ?? OcrEngine.TryCreateFromUserProfileLanguages();

    public bool ErkenntText => Leser is not null;

    public async Task<string?> TextErkennen(byte[] bild)
    {
        if (Leser is not { } leser) return null;
        try
        {
            using var quelle = new InMemoryRandomAccessStream();
            await quelle.WriteAsync(bild.AsBuffer());
            quelle.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(quelle);
            var faktor = Math.Min(1, Math.Min(3000, OcrEngine.MaxImageDimension) / (double)Math.Max(decoder.PixelWidth, decoder.PixelHeight));
            var groesse = new BitmapTransform { ScaledWidth = (uint)(decoder.PixelWidth * faktor), ScaledHeight = (uint)(decoder.PixelHeight * faktor), InterpolationMode = BitmapInterpolationMode.Fant };
            using var punkte = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, groesse, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
            return string.Join('\n', (await leser.RecognizeAsync(punkte)).Lines.Select(z => z.Text));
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

    public bool KannAnmelden => true;

    public Task<Uri> ImBrowserAnmelden(Func<string, Uri> adresse, CancellationToken abbruch) =>
        Ruecksprung.Abwarten(adresse, ziel => BrowserOeffnen(ziel), abbruch);

    public Task BrowserOeffnen(Uri adresse)
    {
        // Nur Webseiten: Die Adresse kann von einem fremden Server stammen und dürfte sonst jedes Programm starten.
        if (adresse.Scheme is not ("https" or "http")) throw new ArgumentException("Keine Webadresse.", nameof(adresse));
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(adresse.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        return Task.CompletedTask;
    }

    public byte[] Schuetzen(byte[] klartext) => ProtectedData.Protect(klartext, null, DataProtectionScope.CurrentUser);
    public byte[] Entschuetzen(byte[] geschuetzt) => ProtectedData.Unprotect(geschuetzt, null, DataProtectionScope.CurrentUser);

    /// <summary>Nur die veröffentlichte Einzeldatei ersetzt sich selbst, nicht der Stand aus der Entwicklung.</summary>
    private static string? Programm => Environment.ProcessPath is { } p && !File.Exists(Path.ChangeExtension(p, ".dll")) && !Path.GetFileNameWithoutExtension(p).Equals("dotnet", StringComparison.OrdinalIgnoreCase) ? p : null;

    public string? Updateart => Programm is null ? null : "windows.exe";
    public bool UpdateBeimBeenden => true;

    public Task UpdateInstallieren(string datei, bool neuStarten)
    {
        var programm = Programm ?? throw new NotSupportedException();
        Programmtausch.Tauschen(programm, datei);
        if (neuStarten) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(programm) { UseShellExecute = false })?.Dispose();
        return Task.CompletedTask;
    }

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
