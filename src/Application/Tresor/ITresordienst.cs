namespace OwnLedger.Application.Tresor;

/// <summary>Ein Tresor, der auf diesem Gerät liegt.</summary>
/// <param name="Cloud">Kurzname des Anbieters, über den er synchronisiert. Null ohne Speicherort oder bei einem Ordner.</param>
public sealed record Tresoreintrag(Guid Id, string Name, bool HatSpeicherort, DateTimeOffset? LetzterAbgleich, string? Cloud = null)
{
    /// <summary>Diesen Text liest die Vorlesefunktion des Geräts.</summary>
    public override string ToString() => Name;
}

/// <summary>Ein gespeicherter Stand der Buchhaltung.</summary>
public sealed record Stand(Guid Id, Guid? Vorgaenger, DateTimeOffset Zeit, string Geraet);

public enum Abgleichergebnis
{
    KeinSpeicherort,
    NichtErreichbar,
    Aktuell,
    Hochgeladen,
    Heruntergeladen,

    /// <summary>Beide Seiten haben sich geändert. Es wurde nichts überschrieben, der Benutzer entscheidet.</summary>
    Konflikt,

    /// <summary>Am Speicherort lag schon einmal ein Stand, jetzt nicht mehr. Er wird nur auf Wunsch neu angelegt.</summary>
    Verschwunden,
}

public sealed record Abgleich(Abgleichergebnis Ergebnis, Stand? Eigener = null, Stand? Anderer = null, IReadOnlyList<string>? FremdeKopien = null);

/// <param name="Gesamt">Belege im Buch.</param>
/// <param name="Vorhanden">Davon auf diesem Gerät.</param>
/// <param name="Bytes">Belegter Speicherplatz auf diesem Gerät.</param>
public sealed record Belegbestand(int Gesamt, int Vorhanden, long Bytes);

public enum Konfliktwahl { EigenenBehalten, AnderenUebernehmen }

public sealed record Sicherung(string Datei, DateTimeOffset Zeit, string Anlass, long Groesse);

public enum Tresorzustand { Gesperrt, Offen }

/// <summary>Anlegen, Öffnen, Sperren, Abgleich und Sicherung eines Tresors.</summary>
public interface ITresordienst
{
    Tresorzustand Zustand { get; }
    Tresoreintrag? Aktueller { get; }
    event EventHandler? ZustandGeaendert;

    /// <summary>Daten wurden durch Abgleich oder Wiederherstellung ausgetauscht, Ansichten müssen neu laden.</summary>
    event EventHandler? DatenErsetzt;

    IReadOnlyList<Tresoreintrag> Vorhandene();

    /// <summary>Legt einen Tresor an und öffnet ihn. Liefert den Wiederherstellungsschlüssel, der nur dieses eine Mal sichtbar ist.</summary>
    Task<string> Anlegen(string name, string passwort);
    Task Oeffnen(Guid id, string passwort);
    Task OeffnenMitWiederherstellung(Guid id, string wiederherstellungsschluessel);

    /// <summary>Für biometrisches Entsperren: der Schlüssel kommt aus dem geschützten Speicher des Geräts.</summary>
    Task OeffnenMitDatenschluessel(Guid id, byte[] datenschluessel);

    /// <summary>Kopie des Datenschlüssels für den geschützten Speicher des Geräts. Der Aufrufer löscht sie.</summary>
    byte[] DatenschluesselFuerGeraet();
    Task Sperren();
    void Umbenennen(string name);

    Task PasswortPruefen(string passwort);
    Task PasswortAendern(string neuesPasswort);
    Task<string> WiederherstellungErneuern();

    /// <summary>Wechselt den Speicherort. Belege, die nur am bisherigen liegen, kommen vorher auf dieses Gerät.</summary>
    /// <param name="ohneFehlende">Auch wechseln, wenn das nicht gelingt.</param>
    /// <exception cref="BelegeFehlenException"/>
    Task SpeicherortSetzen(string? kennung, bool ohneFehlende = false, Uebertragung? uebertragung = null);
    /// <summary>Synchronisiert. Ein Abbruch lässt hier und am Speicherort den letzten vollständigen Stand gelten, das nächste Mal geht es dort weiter.</summary>
    Task<Abgleich> Abgleichen(bool verschwundenenNeuAnlegen = false, Uebertragung? uebertragung = null);
    Task KonfliktLoesen(Konfliktwahl wahl, Uebertragung? uebertragung = null);

    /// <summary>
    /// Lädt fehlende Belege oder entfernt lange nicht benutzte vom Gerät. Entfernt wird nur, was in voller Größe am Speicherort liegt.
    /// Der Vergleich mit dem Speicherort läuft höchstens einmal am Tag.
    /// </summary>
    /// <param name="freigebenNachTagen">Null lädt alle Belege und entfernt keinen.</param>
    /// <param name="gleich">Auch vergleichen, wenn es heute schon geschehen ist.</param>
    /// <returns>Anzahl der geladenen Belege.</returns>
    Task<int> BelegePflegen(int? freigebenNachTagen, bool gleich = false, Uebertragung? uebertragung = null);

    Belegbestand Belegbestand();

    /// <summary>Holt einen Tresor von einem Speicherort auf dieses Gerät, ohne ihn zu öffnen. Belege kommen erst, wenn sie gebraucht werden.</summary>
    Task<Tresoreintrag> VomSpeicherortHolen(string kennung, Uebertragung? uebertragung = null);

    Task<Sicherung> Sichern(string anlass);
    IReadOnlyList<Sicherung> Sicherungen();
    Task SicherungWiederherstellen(string datei);

    /// <summary>Schreibt den ganzen Tresor samt Belegen verschlüsselt in eine Datei. Fehlende Belege holt er vorher.</summary>
    /// <returns>Anzahl der Belege, die es auch am Speicherort nicht gibt.</returns>
    /// <exception cref="BelegeFehlenException">Der Speicherort ist nicht erreichbar.</exception>
    Task<int> Exportieren(Stream ziel, Uebertragung? uebertragung = null);

    /// <summary>Liest eine Exportdatei ein, ohne sie zu öffnen. Ein vorhandener gleicher Tresor wird vorher gesichert.</summary>
    Task<Tresoreintrag> Importieren(Stream quelle);

    /// <summary>Entfernt den Tresor von diesem Gerät. Stände am Speicherort bleiben.</summary>
    Task VomGeraetEntfernen(Guid id);
}
