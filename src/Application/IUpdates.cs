using OwnLedger.Application.Tresor;

namespace OwnLedger.Application;

/// <param name="Groesse">Größe der Datei in Byte.</param>
public sealed record Update(Version Version, long Groesse, Uri Datei, Uri Pruefsummen, Uri Signatur)
{
    public string Nummer => Version.ToString(3);
}

/// <summary>Sucht auf GitHub nach einer neueren Version. Übertragen wird dabei nichts außer der Anfrage selbst.</summary>
public interface IUpdates
{
    /// <summary>Kann sich die App auf diesem Gerät selbst aktualisieren?</summary>
    bool Moeglich { get; }

    /// <summary>Liefert die neueste Version für dieses Gerät oder null, wenn es keine neuere gibt.</summary>
    Task<Update?> Suchen(Version jetzige, CancellationToken abbruch = default);

    /// <summary>Lädt die Datei und prüft, ob sie vom Entwickler stammt. Liefert ihren Pfad. Eine schon geladene wird nur geprüft.</summary>
    Task<string> Laden(Update update, CancellationToken abbruch = default, Uebertragung? uebertragung = null);

    /// <summary>Löscht geladene Dateien, die nicht mehr gebraucht werden.</summary>
    void Aufraeumen();
}
