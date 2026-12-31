using Android.Content;
using Android.Hardware.Biometrics;
using Android.OS;
using Android.Provider;
using Android.Security.Keystore;
using AndroidX.Core.Content;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;
using Prototyp.Dienste;

namespace Prototyp.Android;

public sealed class AndroidGeraet : IGeraet
{
    private const string Speicher = "AndroidKeyStore";
    private const string Alias = "prototyp-tresor";
    private const int Stark = (int)BiometricManagerAuthenticators.BiometricStrong;

    private static MainActivity Aktivitaet => MainActivity.Aktuell ?? throw new InvalidOperationException("App ist nicht sichtbar.");
    private string Ablage => Path.Combine(Datenordner, "biometrie.bin");

    public string Name => $"{Build.Manufacturer} {Build.Model}, Android {Build.VERSION.Release}";
    public string Datenordner => global::Android.App.Application.Context.FilesDir!.AbsolutePath;
    public bool HatKamera => true;

    public async Task<byte[]?> FotoAufnehmenAsync()
    {
        var ordner = Path.Combine(Aktivitaet.CacheDir!.AbsolutePath, "fotos");
        Directory.CreateDirectory(ordner);
        // Die Kamera-App schreibt unverschlüsselt in den privaten Zwischenspeicher, danach wird sofort gelöscht.
        var pfad = Path.Combine(ordner, $"{Guid.NewGuid():N}.jpg");
        try
        {
            var uri = FileProvider.GetUriForFile(Aktivitaet, "de.prototyp.buchhaltung.dateien", new Java.IO.File(pfad))!;
            var absicht = new Intent(MediaStore.ActionImageCapture);
            absicht.PutExtra(MediaStore.ExtraOutput, uri);
            absicht.ClipData = ClipData.NewRawUri("", uri);
            absicht.AddFlags(ActivityFlags.GrantWriteUriPermission | ActivityFlags.GrantReadUriPermission);
            if (!await Aktivitaet.KameraStarten(absicht)) return null;
            return await File.ReadAllBytesAsync(pfad);
        }
        finally { File.Delete(pfad); }
    }

    public Task<string?> BiometrieHindernisAsync()
    {
        var verwalter = (BiometricManager)global::Android.App.Application.Context.GetSystemService(Context.BiometricService)!;
        var stand = verwalter.CanAuthenticate(Stark);
        return Task.FromResult(stand == BiometricCode.Success ? null : $"Starke Biometrie nicht nutzbar: {stand}");
    }

    public async Task SchluesselHinterlegenAsync(byte[] schluessel)
    {
        // Der Schlüssel im Keystore ist nur nach jeder einzelnen biometrischen Prüfung benutzbar.
        var erzeuger = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, Speicher)!;
        erzeuger.Init(new KeyGenParameterSpec.Builder(Alias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
            .SetBlockModes(KeyProperties.BlockModeGcm)!
            .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)!
            .SetKeySize(256)!
            .SetUserAuthenticationRequired(true)!
            .SetUserAuthenticationParameters(0, (int)KeyPropertiesAuthType.BiometricStrong)!
            .SetInvalidatedByBiometricEnrollment(true)!
            .Build());
        var chiffre = Cipher.GetInstance("AES/GCM/NoPadding")!;
        chiffre.Init(Javax.Crypto.CipherMode.EncryptMode, erzeuger.GenerateKey());
        chiffre = await BestaetigenAsync(chiffre, "Biometrie einrichten");
        var iv = chiffre.GetIV()!;
        byte[] inhalt = [(byte)iv.Length, .. iv, .. chiffre.DoFinal(schluessel)!];
        await File.WriteAllBytesAsync(Ablage, inhalt);
    }

    public async Task<byte[]> SchluesselEntsperrenAsync()
    {
        if (!File.Exists(Ablage)) throw new InvalidOperationException("Biometrie ist noch nicht eingerichtet.");
        var inhalt = await File.ReadAllBytesAsync(Ablage);
        var speicher = KeyStore.GetInstance(Speicher)!;
        speicher.Load(null);
        var ende = 1 + inhalt[0];
        var chiffre = Cipher.GetInstance("AES/GCM/NoPadding")!;
        chiffre.Init(Javax.Crypto.CipherMode.DecryptMode, speicher.GetKey(Alias, null), new GCMParameterSpec(128, inhalt[1..ende]));
        chiffre = await BestaetigenAsync(chiffre, "Testtresor entsperren");
        return chiffre.DoFinal(inhalt[ende..])!;
    }

    private static Task<Cipher> BestaetigenAsync(Cipher chiffre, string titel)
    {
        var antwort = new Antwort();
        var abbruch = new CancellationSignal();
        var ausfuehrer = Aktivitaet.MainExecutor!;
        new BiometricPrompt.Builder(Aktivitaet)
            .SetTitle(titel)
            .SetAllowedAuthenticators(Stark)
            .SetNegativeButton("Abbrechen", ausfuehrer, new Klick(() => { abbruch.Cancel(); antwort.Ergebnis.TrySetCanceled(); }))
            .Build()
            .Authenticate(new BiometricPrompt.CryptoObject(chiffre), abbruch, ausfuehrer, antwort);
        return antwort.Ergebnis.Task;
    }

    private sealed class Klick(Action aktion) : Java.Lang.Object, IDialogInterfaceOnClickListener
    {
        public void OnClick(IDialogInterface? dialog, int which) => aktion();
    }

    private sealed class Antwort : BiometricPrompt.AuthenticationCallback
    {
        public TaskCompletionSource<Cipher> Ergebnis { get; } = new();

        public override void OnAuthenticationSucceeded(BiometricPrompt.AuthenticationResult? result) =>
            Ergebnis.TrySetResult(result!.CryptoObject!.Cipher!);

        public override void OnAuthenticationError(BiometricErrorCode errorCode, Java.Lang.ICharSequence? errString) =>
            Ergebnis.TrySetException(new UnauthorizedAccessException($"{errString} ({errorCode})"));
    }
}
