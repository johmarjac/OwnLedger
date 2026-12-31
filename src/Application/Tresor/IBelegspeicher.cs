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

    /// <exception cref="BelegFehltException"/>
    /// <exception cref="BelegBeschaedigtException"/>
    byte[] Lesen(Guid id, string pruefsumme);

    /// <summary>Vergleicht die Dateien mit den in der Datenbank bekannten Belegen.</summary>
    Belegpruefung Pruefen(IReadOnlyDictionary<Guid, string> erwartet);

    /// <summary>Entfernt eine Datei, die nirgends mehr verwendet wird, zum Beispiel aus einem verworfenen Entwurf.</summary>
    void Loeschen(Guid id);
}

public sealed class BelegFehltException() : FachlicherFehler("Die Belegdatei fehlt auf diesem Gerät. Ein Abgleich mit dem Speicherort holt sie zurück, falls sie dort liegt.");

public sealed class BelegBeschaedigtException() : FachlicherFehler("Die Belegdatei ist beschädigt oder wurde verändert.");
