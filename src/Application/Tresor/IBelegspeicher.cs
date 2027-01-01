namespace OwnLedger.Application.Tresor;

/// <summary>Kennung und Prüfsumme (SHA-256) eines abgelegten Originals.</summary>
public sealed record Belegablage(Guid Id, string Pruefsumme, long Groesse);

public sealed record Belegpruefung(IReadOnlyList<Guid> Fehlend, IReadOnlyList<Guid> Beschaedigt, IReadOnlyList<Guid> Verwaist)
{
    public bool InOrdnung => Fehlend.Count == 0 && Beschaedigt.Count == 0;
}

/// <summary>Einzeln verschlüsselte Belege des offenen Tresors. Abgelegte Dateien werden nie überschrieben.</summary>
public interface IBelegspeicher
{
    Belegablage Ablegen(byte[] original);

    /// <summary>Liegt die Datei auf diesem Gerät? Sonst holt <see cref="Lesen"/> sie vom Speicherort, das kann dauern.</summary>
    bool Vorhanden(Guid id);

    /// <exception cref="BelegFehltException"/>
    /// <exception cref="BelegBeschaedigtException"/>
    byte[] Lesen(Guid id, string pruefsumme);

    /// <summary>Vergleicht die Dateien mit den in der Datenbank bekannten Belegen.</summary>
    Belegpruefung Pruefen(IReadOnlyDictionary<Guid, string> erwartet);

    /// <summary>Entfernt eine Datei, die nirgends mehr verwendet wird, zum Beispiel aus einem verworfenen Entwurf.</summary>
    void Loeschen(Guid id);
}

public sealed class BelegFehltException() : FachlicherFehler("Der Beleg liegt weder auf diesem Gerät noch am Speicherort. Vielleicht hat ihn ein anderes Gerät noch nicht synchronisiert.");

/// <summary>Ein Teil der Belege liegt nicht auf diesem Gerät und ließ sich nicht laden.</summary>
public sealed class BelegeFehlenException(int anzahl) : FachlicherFehler($"{anzahl:N0} Belege liegen nicht auf diesem Gerät und ließen sich nicht laden.")
{
    public int Anzahl { get; } = anzahl;
}

public sealed class BelegBeschaedigtException() : FachlicherFehler("Die Belegdatei ist beschädigt oder wurde verändert.");
