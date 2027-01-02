namespace OwnLedger.Application.Tresor;

/// <summary>Verschlüsselte Datenbankdatei eines Tresors.</summary>
public interface IDatenbank
{
    bool IstOffen { get; }

    /// <summary>Öffnet die Datei oder legt sie an und bringt das Schema auf den aktuellen Stand.</summary>
    /// <exception cref="DatenbankException">Datei ist beschädigt, veraltet die App oder passt nicht zum Schlüssel.</exception>
    void Oeffnen(string pfad, Datenschluessel schluessel, string geraet);

    void Schliessen();

    /// <summary>Schreibt einen in sich stimmigen Stand in eine neue Datei, ebenfalls verschlüsselt.</summary>
    void KopieSchreiben(string ziel);

    /// <summary>Kennungen aller Belege im Buch mit der Größe des Originals.</summary>
    IReadOnlyDictionary<Guid, long> Belege();

    /// <summary>Prüft die Datei auf Beschädigungen. Leer, wenn alles in Ordnung ist.</summary>
    IReadOnlyList<string> Pruefen();

    /// <summary>Wird nach jeder gespeicherten Änderung ausgelöst.</summary>
    event EventHandler<Aenderung>? Geaendert;
}

/// <param name="nebenbei">Die App hat von selbst etwas ergänzt, zum Beispiel den erkannten Text eines Belegs.</param>
public sealed class Aenderung(bool nebenbei) : EventArgs
{
    public bool Nebenbei { get; } = nebenbei;
}

public sealed class DatenbankException(string meldung, Exception? ursache = null) : FachlicherFehler(meldung, ursache);

/// <summary>Eintrag im Änderungsprotokoll. <paramref name="Inhalt"/> ist JSON.</summary>
public sealed record Protokolleintrag(long Nr, DateTimeOffset Zeit, string Geraet, string Vorgang, string Objekt, string ObjektId, string Inhalt);

public interface IAenderungsprotokoll
{
    IReadOnlyList<Protokolleintrag> Lesen(string? objekt = null, string? objektId = null, int hoechstens = 500);

    /// <summary>Nummer des ersten Eintrags, dessen Prüfsumme nicht stimmt, oder null, wenn die Kette in Ordnung ist.</summary>
    long? ErsterFehler();
}
