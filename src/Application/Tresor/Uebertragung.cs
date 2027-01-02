namespace OwnLedger.Application.Tresor;

/// <param name="Was">Zum Beispiel „Belege werden hochgeladen“.</param>
/// <param name="Gesamt">Anzahl der Dateien, 0 bei einer einzelnen.</param>
/// <param name="GesamtBytes">0, wenn die Größe nicht bekannt ist.</param>
/// <param name="Abschnitt">Zählt mit jedem neuen Abschnitt hoch.</param>
public sealed record Uebertragungsstand(string Was, int Fertig, int Gesamt, long Bytes, long GesamtBytes, int Abschnitt);

/// <summary>Stand einer laufenden Übertragung und der Weg, sie abzubrechen. Die Arbeit schreibt hinein, die Oberfläche fragt ab.</summary>
public sealed class Uebertragung(CancellationToken abbruch = default)
{
    private readonly Lock _sperre = new();
    private Uebertragungsstand? _stand;

    public CancellationToken Abbruch => abbruch;

    /// <summary>Null, solange noch nichts übertragen wird.</summary>
    public Uebertragungsstand? Stand { get { lock (_sperre) return _stand; } }

    public void Beginnen(string was, int anzahl = 0, long bytes = 0)
    {
        lock (_sperre) _stand = new(was, 0, anzahl, 0, bytes, (_stand?.Abschnitt ?? 0) + 1);
    }

    /// <summary>Negativ, wenn ein Teil noch einmal übertragen wird.</summary>
    public void Weiter(long bytes)
    {
        lock (_sperre) if (_stand is { } s) _stand = s with { Bytes = s.Bytes + bytes };
    }

    public void DateiFertig()
    {
        lock (_sperre) if (_stand is { } s) _stand = s with { Fertig = s.Fertig + 1 };
    }
}
