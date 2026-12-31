namespace Prototyp.Dienste;

/// <summary>Alles, was Windows und Android unterschiedlich lösen.</summary>
public interface IGeraet
{
    string Name { get; }
    string Datenordner { get; }
    bool HatKamera { get; }

    /// <summary>Foto in voller Auflösung, null bei Abbruch.</summary>
    Task<byte[]?> FotoAufnehmenAsync();

    /// <summary>null, wenn Biometrie nutzbar ist, sonst der Grund.</summary>
    Task<string?> BiometrieHindernisAsync();

    /// <summary>Legt den Schlüssel so ab, dass er nur nach biometrischer Prüfung lesbar ist.</summary>
    Task SchluesselHinterlegenAsync(byte[] schluessel);

    Task<byte[]> SchluesselEntsperrenAsync();
}
