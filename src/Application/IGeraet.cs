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

    bool ErkenntText { get; }

    /// <summary>Liest gedruckten Text aus einem Bild, ohne es zu versenden. Null, wenn es nicht geht.</summary>
    Task<string?> TextErkennen(byte[] bild);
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
