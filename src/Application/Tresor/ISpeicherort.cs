namespace OwnLedger.Application.Tresor;

/// <summary>
/// Ordner, über den Geräte ihre Stände austauschen, zum Beispiel ein von Syncthing oder einer Cloud abgeglichener.
/// Pfade sind relativ mit höchstens einem Unterordner und "/" als Trenner.
/// </summary>
public interface ISpeicherort
{
    /// <summary>Anzeigename für den Benutzer.</summary>
    string Name { get; }

    Task<bool> Erreichbar();

    /// <summary>Dateinamen in einem Unterordner, "" für den Hauptordner. Leer, wenn der Unterordner fehlt.</summary>
    Task<IReadOnlyList<string>> Auflisten(string ordner);

    /// <summary>Wie <see cref="Auflisten"/>, mit der Größe jeder Datei in Bytes. Negativ, wenn der Anbieter sie nicht verrät.</summary>
    Task<IReadOnlyDictionary<string, long>> Groessen(string ordner);

    /// <summary>Öffnet eine Datei zum Lesen oder liefert null, wenn sie fehlt.</summary>
    Task<Stream?> Lesen(string pfad);

    /// <summary>Schreibt eine Datei vollständig und legt den Unterordner bei Bedarf an.</summary>
    Task Schreiben(string pfad, Stream inhalt);

    /// <summary>Benennt eine Datei im selben Ordner um und ersetzt dabei das Ziel.</summary>
    Task Umbenennen(string pfad, string neuerName);

    /// <summary>Löscht eine Datei. Fehlt sie, ist das kein Fehler.</summary>
    Task Loeschen(string pfad);
}

/// <summary>Öffnet einen früher gewählten Speicherort anhand seiner gespeicherten Kennung.</summary>
public interface ISpeicherortAnbieter
{
    Task<ISpeicherort?> Oeffnen(string kennung);
}

/// <summary>Öffnet Ordner des Geräts. Jede Plattform bringt ihren eigenen mit.</summary>
public interface IOrdnerAnbieter : ISpeicherortAnbieter;
