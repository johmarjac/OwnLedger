namespace OwnLedger.Infrastructure.Daten;

/// <summary>
/// Schemastände in fester Reihenfolge. Ein veröffentlichter Eintrag wird nie geändert, Änderungen kommen als neuer Eintrag dazu.
/// </summary>
internal static class Migrationen
{
    public static readonly string[] Alle =
    [
        // 1: Änderungsprotokoll
        """
        CREATE TABLE protokoll(
            nr INTEGER PRIMARY KEY,
            zeit TEXT NOT NULL,
            geraet TEXT NOT NULL,
            vorgang TEXT NOT NULL,
            objekt TEXT NOT NULL,
            objekt_id TEXT NOT NULL,
            inhalt TEXT NOT NULL,
            pruefsumme BLOB NOT NULL) STRICT;
        CREATE INDEX protokoll_objekt ON protokoll(objekt, objekt_id);
        CREATE TRIGGER protokoll_fest_1 BEFORE UPDATE ON protokoll BEGIN SELECT RAISE(ABORT, 'Das Änderungsprotokoll ist unveränderlich.'); END;
        CREATE TRIGGER protokoll_fest_2 BEFORE DELETE ON protokoll BEGIN SELECT RAISE(ABORT, 'Das Änderungsprotokoll ist unveränderlich.'); END;
        CREATE TABLE einstellung(schluessel TEXT PRIMARY KEY, wert TEXT NOT NULL) STRICT;
        """,
    ];
}
