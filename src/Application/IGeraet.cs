namespace OwnLedger.Application;

/// <summary>Funktionen, die jede Plattform selbst mitbringt.</summary>
public interface IGeraet
{
    string Name { get; }

    /// <summary>Grund, warum biometrisches Entsperren nicht geht, oder null, wenn es möglich ist.</summary>
    Task<string?> BiometrieHindernis();

    bool HatSchluessel(Guid tresor);

    /// <summary>Legt den Schlüssel so ab, dass er nur nach biometrischer Prüfung wieder herauskommt.</summary>
    Task SchluesselHinterlegen(Guid tresor, byte[] schluessel);

    /// <summary>Liefert den Schlüssel oder null, wenn der Benutzer abgebrochen hat.</summary>
    Task<byte[]?> SchluesselHolen(Guid tresor);

    void SchluesselVergessen(Guid tresor);

    bool HatKamera { get; }

    /// <summary>Nimmt ein Foto auf. Null, wenn der Benutzer abgebrochen hat.</summary>
    Task<byte[]?> FotoAufnehmen();

    /// <summary>Stellt die ersten Seiten eines PDF als PNG dar. Null, wenn das System das nicht kann.</summary>
    Task<IReadOnlyList<byte[]>?> PdfAnzeigen(byte[] pdf, int hoechstensSeiten);

    /// <summary>Vorgabe, nach wie vielen Tagen ohne Nutzung ein Beleg vom Gerät verschwindet. 0 behält alle.</summary>
    int BelegeFreigebenNach => 0;

    bool ErkenntText { get; }

    /// <summary>Liest gedruckten Text aus einem Bild, ohne es zu versenden. Null, wenn es nicht geht.</summary>
    Task<string?> TextErkennen(byte[] bild);

    /// <summary>Kann das Gerät eine Anmeldung im Browser öffnen, ihre Antwort empfangen und Geheimnisse geschützt ablegen?</summary>
    bool KannAnmelden => false;

    /// <summary>Öffnet den Browser und wartet, bis er zur App zurückkehrt.</summary>
    /// <param name="adresse">Baut aus der Rückadresse dieses Geräts die Adresse der Anmeldung.</param>
    Task<Uri> ImBrowserAnmelden(Func<string, Uri> adresse, CancellationToken abbruch) => throw new NotSupportedException();

    /// <summary>Öffnet eine Seite im Browser, ohne auf eine Antwort zu warten.</summary>
    Task BrowserOeffnen(Uri adresse) => throw new NotSupportedException();

    /// <summary>Verwaltet das Gerät die Anmeldung bei Google selbst? Auf Android lässt Google den Weg über den Browser nicht zu.</summary>
    bool HatGoogleAnmeldung => false;

    /// <summary>Lässt ein Google-Konto des Geräts wählen und den Zugriff erlauben. Liefert den Namen des Kontos.</summary>
    Task<string> GoogleAnmelden(string recht, CancellationToken abbruch) => throw new NotSupportedException();

    /// <summary>Liefert ein Zugriffstoken für das Konto. Null, wenn der Benutzer den Zugriff neu erlauben müsste.</summary>
    /// <param name="abgelehnt">Ein Token, das Google nicht mehr annimmt.</param>
    Task<string?> GoogleZugriff(string konto, string recht, string? abgelehnt, CancellationToken abbruch) => throw new NotSupportedException();

    /// <summary>Verschlüsselt mit einem Schlüssel, der dieses Gerät nicht verlässt.</summary>
    byte[] Schuetzen(byte[] klartext) => throw new NotSupportedException();

    /// <exception cref="System.Security.Cryptography.CryptographicException">Der Schlüssel passt nicht mehr.</exception>
    byte[] Entschuetzen(byte[] geschuetzt) => throw new NotSupportedException();

    /// <summary>Endung der Datei, mit der sich die App auf diesem Gerät selbst aktualisiert, oder null, wenn sie das nicht kann.</summary>
    string? Updateart => null;

    /// <summary>Lässt sich ein Update unbemerkt einsetzen, während das Programm endet?</summary>
    bool UpdateBeimBeenden => false;

    /// <summary>Holt die Erlaubnis zum Installieren, falls das System eine verlangt.</summary>
    Task<bool> UpdateErlauben() => Task.FromResult(true);

    /// <summary>Installiert eine geprüfte Datei. Auf Android endet die App dabei.</summary>
    Task UpdateInstallieren(string datei, bool neuStarten) => throw new NotSupportedException();
}

/// <summary>Gerät ohne Biometrie und Kamera.</summary>
public sealed class EinfachesGeraet : IGeraet
{
    public string Name => Environment.MachineName;
    public Task<string?> BiometrieHindernis() => Task.FromResult<string?>("Auf diesem System nicht verfügbar.");
    public bool HatSchluessel(Guid tresor) => false;
    public Task SchluesselHinterlegen(Guid tresor, byte[] schluessel) => throw new NotSupportedException();
    public Task<byte[]?> SchluesselHolen(Guid tresor) => Task.FromResult<byte[]?>(null);
    public void SchluesselVergessen(Guid tresor) { }
    public bool HatKamera => false;
    public Task<byte[]?> FotoAufnehmen() => Task.FromResult<byte[]?>(null);
    public Task<IReadOnlyList<byte[]>?> PdfAnzeigen(byte[] pdf, int hoechstensSeiten) => Task.FromResult<IReadOnlyList<byte[]>?>(null);
    public bool ErkenntText => false;
    public Task<string?> TextErkennen(byte[] bild) => Task.FromResult<string?>(null);
}
