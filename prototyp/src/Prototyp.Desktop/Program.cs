using System.Runtime.InteropServices;
using Avalonia;
using Prototyp;
using Prototyp.Dienste;
#if WINDOWS
using System.Security.Cryptography;
using Avalonia.Controls.ApplicationLifetimes;
using Windows.Security.Credentials.UI;
#endif

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        App.Geraet = new DesktopGeraet();
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace().StartWithClassicDesktopLifetime(args);
    }
}

internal sealed class DesktopGeraet : IGeraet
{
    public DesktopGeraet() => Directory.CreateDirectory(Datenordner);

    public string Name => RuntimeInformation.OSDescription;
    public string Datenordner { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BuchhaltungPrototyp");
    public bool HatKamera => false;
    public Task<byte[]?> FotoAufnehmenAsync() => throw new NotSupportedException();

#if WINDOWS
    // Nur für den Prototyp: Windows Hello fragt hier ab, bindet den Schlüssel aber nicht an die Hardware.
    private string Ablage => Path.Combine(Datenordner, "hello.bin");

    public async Task<string?> BiometrieHindernisAsync()
    {
        var stand = await UserConsentVerifier.CheckAvailabilityAsync();
        return stand == UserConsentVerifierAvailability.Available ? null : $"Windows Hello nicht nutzbar: {stand}";
    }

    public Task SchluesselHinterlegenAsync(byte[] schluessel) =>
        File.WriteAllBytesAsync(Ablage, ProtectedData.Protect(schluessel, null, DataProtectionScope.CurrentUser));

    public async Task<byte[]> SchluesselEntsperrenAsync()
    {
        if (!File.Exists(Ablage)) throw new InvalidOperationException("Biometrie ist noch nicht eingerichtet.");
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { } haupt })
            throw new InvalidOperationException("Kein Hauptfenster.");
        var fenster = haupt.TryGetPlatformHandle()!.Handle;
        var antwort = await UserConsentVerifierInterop.RequestVerificationForWindowAsync(fenster, "Testtresor entsperren");
        if (antwort != UserConsentVerificationResult.Verified) throw new UnauthorizedAccessException($"Nicht bestätigt: {antwort}");
        return ProtectedData.Unprotect(await File.ReadAllBytesAsync(Ablage), null, DataProtectionScope.CurrentUser);
    }
#else
    public Task<string?> BiometrieHindernisAsync() => Task.FromResult<string?>("Auf diesem System nicht umgesetzt.");
    public Task SchluesselHinterlegenAsync(byte[] schluessel) => throw new NotSupportedException();
    public Task<byte[]> SchluesselEntsperrenAsync() => throw new NotSupportedException("Auf diesem System nicht umgesetzt.");
#endif
}
