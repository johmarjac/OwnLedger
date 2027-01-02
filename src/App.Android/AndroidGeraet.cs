using Android.Content;
using Android.Accounts;
using Android.Graphics;
using Path = System.IO.Path;
using Android.Hardware.Biometrics;
using Android.OS;
using Android.Provider;
using OperationCanceledException = System.OperationCanceledException;
using Android.Security.Keystore;
using AndroidX.Core.Content;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;
using OwnLedger.Application;

namespace OwnLedger.App.Android;

/// <summary>Biometrie über den Android Keystore: der Schlüssel ist nur direkt nach einer erfolgreichen Prüfung benutzbar.</summary>
public sealed class AndroidGeraet(Datenordner ordner) : IGeraet
{
    private const string Speicher = "AndroidKeyStore";
    private const int Stark = (int)BiometricManagerAuthenticators.BiometricStrong;

    private static MainActivity Aktivitaet => MainActivity.Aktuell ?? throw new OperationCanceledException();

    public string Name => Build.Model ?? "Android";
    public bool HatKamera => global::Android.App.Application.Context.PackageManager!.HasSystemFeature(global::Android.Content.PM.PackageManager.FeatureCameraAny!);

    public string Updateart => "android.apk";

    public async Task<bool> UpdateErlauben()
    {
        var verwaltung = global::Android.App.Application.Context.PackageManager!;
        if (!verwaltung.CanRequestPackageInstalls()) await Aktivitaet.ErlaubnisFragen();
        return verwaltung.CanRequestPackageInstalls();
    }

    public Task UpdateInstallieren(string datei, bool neuStarten) => Installation.Starten(datei);

    public async Task<byte[]?> FotoAufnehmen()
    {
        var fotos = Path.Combine(Aktivitaet.CacheDir!.AbsolutePath, "fotos");
        // Reste eines abgebrochenen Fotos liegen unverschlüsselt da und müssen weg.
        if (Directory.Exists(fotos)) Directory.Delete(fotos, recursive: true);
        Directory.CreateDirectory(fotos);
        var pfad = Path.Combine(fotos, $"{Guid.NewGuid():N}.jpg");
        try
        {
            var uri = FileProvider.GetUriForFile(Aktivitaet, "de.ownledger.app.dateien", new Java.IO.File(pfad))!;
            var absicht = new Intent(MediaStore.ActionImageCapture);
            absicht.PutExtra(MediaStore.ExtraOutput, uri);
            absicht.ClipData = ClipData.NewRawUri("", uri);
            absicht.AddFlags(ActivityFlags.GrantWriteUriPermission | ActivityFlags.GrantReadUriPermission);
            if (!await Aktivitaet.KameraStarten(absicht) || !File.Exists(pfad)) return null;
            return await File.ReadAllBytesAsync(pfad);
        }
        catch (ActivityNotFoundException) { throw new FachlicherFehler("Auf diesem Gerät wurde keine Kamera-App gefunden."); }
        finally { File.Delete(pfad); }
    }

    public Task<IReadOnlyList<byte[]>?> PdfAnzeigen(byte[] pdf, int hoechstensSeiten) => Task.Run<IReadOnlyList<byte[]>?>(() =>
    {
        // Der Android-Darsteller braucht eine Datei. Diese liegt nur im Arbeitsspeicher, nie entschlüsselt auf dem Gerät.
        var speicher = global::Android.Systems.Os.Memfd_create("beleg", 0)!;
        try
        {
            using (var schreiben = new Java.IO.FileOutputStream(speicher))
            {
                schreiben.Write(pdf);
                using var griff = ParcelFileDescriptor.Dup(speicher)!;
                using var dokument = new global::Android.Graphics.Pdf.PdfRenderer(griff);
                var seiten = new List<byte[]>();
                for (var nr = 0; nr < Math.Min(dokument.PageCount, hoechstensSeiten); nr++)
                {
                    using var seite = dokument.OpenPage(nr)!;
                    using var bild = global::Android.Graphics.Bitmap.CreateBitmap(1400, Math.Max(1, 1400 * seite.Height / seite.Width), global::Android.Graphics.Bitmap.Config.Argb8888!)!;
                    bild.EraseColor(global::Android.Graphics.Color.White);
                    seite.Render(bild, null, null, global::Android.Graphics.Pdf.PdfRenderMode.ForDisplay);
                    using var ziel = new MemoryStream();
                    bild.Compress(global::Android.Graphics.Bitmap.CompressFormat.Png!, 100, ziel);
                    seiten.Add(ziel.ToArray());
                }
                return seiten;
            }
        }
        catch (Exception e) when (e is Java.IO.IOException or Java.Lang.SecurityException) { return null; }
    });

    public int BelegeFreigebenNach => 30;

    public bool ErkenntText => true;

    public Task<string?> TextErkennen(byte[] bild) => Task.Run(() =>
    {
        try
        {
            // Der Decoder dreht Fotos schon richtig herum.
            using var quelle = ImageDecoder.CreateSource(Java.Nio.ByteBuffer.Wrap(bild)!);
            using var karte = ImageDecoder.DecodeBitmap(quelle, new Verkleinern());
            var punkte = Java.Nio.ByteBuffer.Allocate(karte.ByteCount)!;
            karte.CopyPixelsToBuffer(punkte);
            punkte.Rewind();
            var daten = new byte[karte.ByteCount];
            punkte.Get(daten);
            return Texterkennung.Lesen(daten, karte.Width, karte.Height);
        }
        catch (Exception e) when (e is Java.IO.IOException or DllNotFoundException or EntryPointNotFoundException) { return null; }
    });

    private sealed class Verkleinern : Java.Lang.Object, ImageDecoder.IOnHeaderDecodedListener
    {
        public void OnHeaderDecoded(ImageDecoder decoder, ImageDecoder.ImageInfo info, ImageDecoder.Source source)
        {
            decoder.Allocator = ImageDecoderAllocator.Software;
            var faktor = Math.Min(1, 2400.0 / Math.Max(info.Size.Width, info.Size.Height));
            decoder.SetTargetSize((int)(info.Size.Width * faktor), (int)(info.Size.Height * faktor));
        }
    }

    public Task<string?> BiometrieHindernis()
    {
        var verwalter = (BiometricManager)global::Android.App.Application.Context.GetSystemService(Context.BiometricService)!;
        return Task.FromResult(verwalter.CanAuthenticate(Stark) switch
        {
            BiometricCode.Success => null,
            BiometricCode.ErrorNoneEnrolled => "Auf dem Gerät ist noch kein Fingerabdruck oder Gesicht mit hoher Sicherheit eingerichtet.",
            BiometricCode.ErrorNoHardware => "Dieses Gerät hat keine ausreichend sichere Biometrie.",
            _ => "Biometrie ist gerade nicht verfügbar.",
        });
    }

    public bool HatSchluessel(Guid tresor) => File.Exists(Ablage(tresor));

    public async Task SchluesselHinterlegen(Guid tresor, byte[] schluessel)
    {
        try
        {
            var erzeuger = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, Speicher)!;
            erzeuger.Init(new KeyGenParameterSpec.Builder(Alias(tresor), KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
                .SetBlockModes(KeyProperties.BlockModeGcm)!
                .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)!
                .SetKeySize(256)!
                .SetUserAuthenticationRequired(true)!
                .SetUserAuthenticationParameters(0, (int)KeyPropertiesAuthType.BiometricStrong)!
                .SetInvalidatedByBiometricEnrollment(true)!
                .Build());
            var chiffre = Cipher.GetInstance("AES/GCM/NoPadding")!;
            chiffre.Init(Javax.Crypto.CipherMode.EncryptMode, erzeuger.GenerateKey());
            chiffre = await Bestaetigen(chiffre, "Biometrie einrichten");
            var iv = chiffre.GetIV()!;
            await File.WriteAllBytesAsync(Ablage(tresor), [(byte)iv.Length, .. iv, .. chiffre.DoFinal(schluessel)!]);
        }
        catch (GeneralSecurityException)
        {
            SchluesselVergessen(tresor);
            throw new FachlicherFehler("Der geschützte Speicher des Geräts hat den Schlüssel nicht angenommen. Dein Passwort funktioniert weiter.");
        }
    }

    public async Task<byte[]?> SchluesselHolen(Guid tresor)
    {
        if (!HatSchluessel(tresor)) return null;
        try
        {
            var inhalt = await File.ReadAllBytesAsync(Ablage(tresor));
            var speicher = KeyStore.GetInstance(Speicher)!;
            speicher.Load(null);
            var ende = 1 + inhalt[0];
            var chiffre = Cipher.GetInstance("AES/GCM/NoPadding")!;
            chiffre.Init(Javax.Crypto.CipherMode.DecryptMode, speicher.GetKey(Alias(tresor), null), new GCMParameterSpec(128, inhalt[1..ende]));
            chiffre = await Bestaetigen(chiffre, "OwnLedger entsperren");
            return chiffre.DoFinal(inhalt[ende..]);
        }
        catch (OperationCanceledException) { return null; }
        catch (GeneralSecurityException)
        {
            // Zum Beispiel nach einem neu angelernten Fingerabdruck: Android macht den Schlüssel dann absichtlich unbrauchbar.
            SchluesselVergessen(tresor);
            throw new FachlicherFehler("Die Biometrie des Geräts hat sich geändert. Bitte öffne den Tresor mit deinem Passwort und richte sie in den Einstellungen neu ein.");
        }
    }

    public void SchluesselVergessen(Guid tresor)
    {
        File.Delete(Ablage(tresor));
        var speicher = KeyStore.GetInstance(Speicher)!;
        speicher.Load(null);
        if (speicher.ContainsAlias(Alias(tresor))) speicher.DeleteEntry(Alias(tresor));
    }

    public bool KannAnmelden => true;

    public async Task<Uri> ImBrowserAnmelden(Func<string, Uri> adresse, CancellationToken abbruch)
    {
        // Ein Empfänger wie am PC ginge nicht: Android friert Apps im Hintergrund ein. Die Rückadresse weckt OwnLedger dagegen auf.
        var antwort = MainActivity.AufRueckkehrWarten(abbruch);
        await BrowserOeffnen(adresse(MainActivity.Rueckadresse));
        return await antwort;
    }

    public Task BrowserOeffnen(Uri adresse)
    {
        // Nur Webseiten: Die Adresse kann von einem fremden Server stammen und dürfte sonst jede App starten.
        if (adresse.Scheme is not ("https" or "http")) throw new ArgumentException("Keine Webadresse.", nameof(adresse));
        try { Aktivitaet.StartActivity(new Intent(Intent.ActionView, global::Android.Net.Uri.Parse(adresse.AbsoluteUri))); }
        catch (ActivityNotFoundException) { throw new FachlicherFehler("Auf diesem Gerät wurde kein Browser gefunden."); }
        return Task.CompletedTask;
    }

    public bool HatGoogleAnmeldung => true;

    private const string Google = "com.google";

    // Bewusst nur die Kontenverwaltung von Android: Googles eigene Bibliothek ist nicht frei und verträgt sich nicht mit der GPL.
    public async Task<string> GoogleAnmelden(string recht, CancellationToken abbruch)
    {
        var aktivitaet = Aktivitaet;
        Intent? wahl;
        try { wahl = await aktivitaet.Fragen(AccountManager.NewChooseAccountIntent(null, null, [Google], null, null, null, null)!, abbruch); }
        catch (ActivityNotFoundException) { throw new FachlicherFehler("Auf diesem Gerät gibt es keine Anmeldung bei Google."); }
        var name = wahl?.GetStringExtra(AccountManager.KeyAccountName) ?? throw new OperationCanceledException();
        var verwaltung = AccountManager.Get(aktivitaet)!;
        try { await Zugriffstoken(verwaltung.GetAuthToken(new Account(name, Google), "oauth2:" + recht, null, aktivitaet, null, null)!, abbruch); }
        catch (System.IO.IOException e) { throw new FachlicherFehler("Google ist gerade nicht erreichbar. Bitte prüfe deine Internetverbindung.", e); }
        return name;
    }

    public async Task<string?> GoogleZugriff(string konto, string recht, string? abgelehnt, CancellationToken abbruch)
    {
        var verwaltung = AccountManager.Get(global::Android.App.Application.Context)!;
        if (abgelehnt is not null) verwaltung.InvalidateAuthToken(Google, abgelehnt);
        return await Zugriffstoken(verwaltung.GetAuthToken(new Account(konto, Google), "oauth2:" + recht, null, false, null, null)!, abbruch);
    }

    /// <summary>Null, wenn Android eine Rückfrage zeigen möchte.</summary>
    private static async Task<string?> Zugriffstoken(IAccountManagerFuture anfrage, CancellationToken abbruch)
    {
        using var _ = abbruch.Register(() => anfrage.Cancel(true));
        try { return await Task.Run(() => (anfrage.Result as Bundle)?.GetString(AccountManager.KeyAuthtoken), CancellationToken.None); }
        catch (global::Android.Accounts.OperationCanceledException e) { throw new OperationCanceledException("Anmeldung bei Google abgebrochen", e); }
        catch (Java.IO.IOException e) { throw new System.IO.IOException("Google ist nicht erreichbar.", e); }
        catch (AuthenticatorException e)
        {
            Fehlerprotokoll.Vermerk("Google-Anmeldung abgelehnt");
            throw new FachlicherFehler("Google hat die Anmeldung abgelehnt.", e);
        }
    }

    public byte[] Schuetzen(byte[] klartext)
    {
        try
        {
            var chiffre = Cipher.GetInstance("AES/GCM/NoPadding")!;
            chiffre.Init(Javax.Crypto.CipherMode.EncryptMode, Geraeteschluessel(anlegen: true));
            var iv = chiffre.GetIV()!;
            return [(byte)iv.Length, .. iv, .. chiffre.DoFinal(klartext)!];
        }
        catch (GeneralSecurityException) { throw new FachlicherFehler("Der geschützte Speicher des Geräts hat die Anmeldung nicht angenommen."); }
    }

    public byte[] Entschuetzen(byte[] geschuetzt)
    {
        try
        {
            if (geschuetzt.Length < 2 || geschuetzt.Length < 1 + geschuetzt[0] || Geraeteschluessel(anlegen: false) is not { } schluessel) throw new System.Security.Cryptography.CryptographicException();
            var ende = 1 + geschuetzt[0];
            var chiffre = Cipher.GetInstance("AES/GCM/NoPadding")!;
            chiffre.Init(Javax.Crypto.CipherMode.DecryptMode, schluessel, new GCMParameterSpec(128, geschuetzt[1..ende]));
            return chiffre.DoFinal(geschuetzt[ende..])!;
        }
        catch (GeneralSecurityException e) { throw new System.Security.Cryptography.CryptographicException("Schlüssel passt nicht.", e); }
    }

    private static IKey? Geraeteschluessel(bool anlegen)
    {
        const string alias = "geraet";
        var speicher = KeyStore.GetInstance(Speicher)!;
        speicher.Load(null);
        if (speicher.GetKey(alias, null) is { } vorhanden || !anlegen) return speicher.GetKey(alias, null);
        var erzeuger = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, Speicher)!;
        erzeuger.Init(new KeyGenParameterSpec.Builder(alias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
            .SetBlockModes(KeyProperties.BlockModeGcm)!.SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)!.SetKeySize(256)!.Build());
        return erzeuger.GenerateKey();
    }

    private string Ablage(Guid tresor) => Path.Combine(ordner.Pfad, $"biometrie-{tresor:N}.bin");

    private static string Alias(Guid tresor) => $"tresor-{tresor:N}";

    private static Task<Cipher> Bestaetigen(Cipher chiffre, string titel)
    {
        var antwort = new Antwort();
        var abbruch = new CancellationSignal();
        var ausfuehrer = Aktivitaet.MainExecutor!;
        new BiometricPrompt.Builder(Aktivitaet)
            .SetTitle(titel)
            .SetAllowedAuthenticators(Stark)
            .SetNegativeButton("Passwort verwenden", ausfuehrer, new Klick(() => { abbruch.Cancel(); antwort.Ergebnis.TrySetCanceled(); }))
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
        public TaskCompletionSource<Cipher> Ergebnis { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override void OnAuthenticationSucceeded(BiometricPrompt.AuthenticationResult? result) =>
            Ergebnis.TrySetResult(result!.CryptoObject!.Cipher!);

        public override void OnAuthenticationError(BiometricErrorCode errorCode, Java.Lang.ICharSequence? errString)
        {
            if (errorCode is BiometricErrorCode.UserCanceled or BiometricErrorCode.Canceled) Ergebnis.TrySetCanceled();
            else Ergebnis.TrySetException(new FachlicherFehler($"{errString}. Dein Passwort funktioniert weiter."));
        }
    }
}
