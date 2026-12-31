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
        // 2: Stammdaten, Buchungen und Belege
        """
        CREATE TABLE steuerstatus(
            ab TEXT PRIMARY KEY, besteuerung TEXT NOT NULL, versteuerung TEXT NOT NULL, voranmeldung TEXT NOT NULL) STRICT;
        CREATE TABLE kontakt(
            id INTEGER PRIMARY KEY, name TEXT NOT NULL, ist_kunde INTEGER NOT NULL, ist_lieferant INTEGER NOT NULL,
            zusatz TEXT NOT NULL, strasse TEXT NOT NULL, plz TEXT NOT NULL, ort TEXT NOT NULL, land TEXT NOT NULL,
            ust_id TEXT NOT NULL, email TEXT NOT NULL, telefon TEXT NOT NULL, kaeuferreferenz TEXT NOT NULL, notiz TEXT NOT NULL, aktiv INTEGER NOT NULL) STRICT;
        CREATE TABLE kategorie(
            id INTEGER PRIMARY KEY, name TEXT NOT NULL, richtung TEXT NOT NULL, posten TEXT NOT NULL, steuerfall TEXT NOT NULL,
            satz TEXT NOT NULL, abzug_prozent INTEGER NOT NULL CHECK(abzug_prozent BETWEEN 0 AND 100), vorsteuer INTEGER NOT NULL, aktiv INTEGER NOT NULL) STRICT;
        CREATE TABLE bereich(id INTEGER PRIMARY KEY, name TEXT NOT NULL, aktiv INTEGER NOT NULL) STRICT;
        CREATE TABLE geldkonto(
            id INTEGER PRIMARY KEY, name TEXT NOT NULL, art TEXT NOT NULL, iban TEXT NOT NULL,
            anfang_cent INTEGER NOT NULL, anfang_am TEXT NOT NULL, aktiv INTEGER NOT NULL) STRICT;
        CREATE TABLE buchung(
            id INTEGER PRIMARY KEY, art TEXT NOT NULL, datum TEXT, text TEXT NOT NULL,
            geldkonto_id INTEGER REFERENCES geldkonto(id), gegenkonto_id INTEGER REFERENCES geldkonto(id), kontakt_id INTEGER REFERENCES kontakt(id),
            belegdatum TEXT, leistungsdatum TEXT, belegnummer TEXT NOT NULL, eur_jahr INTEGER,
            fest INTEGER NOT NULL DEFAULT 0, storno_von INTEGER UNIQUE REFERENCES buchung(id), rechnung_id INTEGER,
            CHECK(datum IS NOT NULL OR belegdatum IS NOT NULL)) STRICT;
        CREATE INDEX buchung_tag ON buchung(coalesce(datum, belegdatum));
        CREATE INDEX buchung_geldkonto ON buchung(geldkonto_id);
        CREATE TABLE position(
            buchung_id INTEGER NOT NULL REFERENCES buchung(id) ON DELETE CASCADE, nr INTEGER NOT NULL,
            kategorie_id INTEGER REFERENCES kategorie(id), bereich_id INTEGER REFERENCES bereich(id),
            betrag_cent INTEGER NOT NULL, steuerfall TEXT NOT NULL, satz TEXT NOT NULL, steuer_cent INTEGER NOT NULL, privat_prozent INTEGER NOT NULL,
            PRIMARY KEY(buchung_id, nr)) STRICT;
        CREATE TRIGGER buchung_fest_1 BEFORE UPDATE ON buchung WHEN OLD.fest=1 BEGIN SELECT RAISE(ABORT, 'Diese Buchung ist festgeschrieben. Sie lässt sich nur noch stornieren.'); END;
        CREATE TRIGGER buchung_fest_2 BEFORE DELETE ON buchung WHEN OLD.fest=1 BEGIN SELECT RAISE(ABORT, 'Diese Buchung ist festgeschrieben. Sie lässt sich nur noch stornieren.'); END;
        CREATE TRIGGER position_fest_1 BEFORE UPDATE ON position WHEN (SELECT fest FROM buchung WHERE id=OLD.buchung_id)=1 BEGIN SELECT RAISE(ABORT, 'Diese Buchung ist festgeschrieben. Sie lässt sich nur noch stornieren.'); END;
        CREATE TRIGGER position_fest_2 BEFORE DELETE ON position WHEN (SELECT fest FROM buchung WHERE id=OLD.buchung_id)=1 BEGIN SELECT RAISE(ABORT, 'Diese Buchung ist festgeschrieben. Sie lässt sich nur noch stornieren.'); END;
        CREATE TRIGGER position_fest_3 BEFORE INSERT ON position WHEN (SELECT fest FROM buchung WHERE id=NEW.buchung_id)=1 BEGIN SELECT RAISE(ABORT, 'Diese Buchung ist festgeschrieben. Sie lässt sich nur noch stornieren.'); END;
        CREATE TABLE wiederholung(
            id INTEGER PRIMARY KEY, vorlage TEXT NOT NULL, rhythmus TEXT NOT NULL, beginn TEXT NOT NULL, ende TEXT, gebucht INTEGER NOT NULL) STRICT;
        CREATE TABLE beleg(
            id TEXT PRIMARY KEY, name TEXT NOT NULL, typ TEXT NOT NULL, groesse INTEGER NOT NULL, pruefsumme TEXT NOT NULL UNIQUE,
            hinzugefuegt TEXT NOT NULL, datum TEXT, notiz TEXT NOT NULL) STRICT;
        CREATE TRIGGER beleg_fest BEFORE UPDATE OF id, typ, groesse, pruefsumme, hinzugefuegt ON beleg BEGIN SELECT RAISE(ABORT, 'Das Original eines Belegs ist unveränderlich.'); END;
        CREATE TABLE beleg_buchung(
            beleg_id TEXT NOT NULL REFERENCES beleg(id), buchung_id INTEGER NOT NULL REFERENCES buchung(id) ON DELETE CASCADE,
            PRIMARY KEY(beleg_id, buchung_id)) STRICT;
        CREATE INDEX beleg_buchung_2 ON beleg_buchung(buchung_id);
        CREATE TRIGGER beleg_buchung_fest BEFORE DELETE ON beleg_buchung WHEN (SELECT fest FROM buchung WHERE id=OLD.buchung_id)=1 BEGIN SELECT RAISE(ABORT, 'Der Beleg gehört zu einer festgeschriebenen Buchung und bleibt dort.'); END;
        INSERT INTO kategorie(name, richtung, posten, steuerfall, satz, abzug_prozent, vorsteuer, aktiv) VALUES
            ('Dienstleistungen','Einnahme','Betriebseinnahmen','Steuerpflichtig','19',100,1,1),
            ('Warenverkauf','Einnahme','Betriebseinnahmen','Steuerpflichtig','19',100,1,1),
            ('Sonstige Einnahmen','Einnahme','Betriebseinnahmen','Steuerpflichtig','19',100,1,1),
            ('Verkauf von Anlagegütern','Einnahme','AnlagenVerkauf','Steuerpflichtig','19',100,1,1),
            ('Private Kfz-Nutzung','Einnahme','PrivateKfzNutzung','Steuerpflichtig','19',100,1,1),
            ('Private Nutzung und Entnahme von Waren','Einnahme','SonstigeEntnahmen','Steuerpflichtig','19',100,1,1),
            ('Umsatzsteuer-Erstattung vom Finanzamt','Einnahme','UmsatzsteuerErstattung','Ohne','0',100,1,1),
            ('Waren und Material','Ausgabe','Waren','Steuerpflichtig','19',100,1,1),
            ('Fremdleistungen','Ausgabe','Fremdleistungen','Steuerpflichtig','19',100,1,1),
            ('Miete für Geschäftsräume','Ausgabe','Raummiete','Ohne','0',100,1,1),
            ('Strom, Heizung, Reinigung','Ausgabe','RaumSonstige','Steuerpflichtig','19',100,1,1),
            ('Telefon und Internet','Ausgabe','Telekommunikation','Steuerpflichtig','19',100,1,1),
            ('Bürobedarf und Arbeitsmittel','Ausgabe','Arbeitsmittel','Steuerpflichtig','19',100,1,1),
            ('Software und EDV','Ausgabe','Edv','Steuerpflichtig','19',100,1,1),
            ('Geringwertige Wirtschaftsgüter','Ausgabe','Gwg','Steuerpflichtig','19',100,1,1),
            ('Werbung','Ausgabe','Werbung','Steuerpflichtig','19',100,1,1),
            ('Reisekosten','Ausgabe','Reisekosten','Steuerpflichtig','7',100,1,1),
            ('Verpflegungsmehraufwand','Ausgabe','Verpflegung','Ohne','0',100,0,1),
            ('Bewirtung von Geschäftspartnern','Ausgabe','Bewirtung','Steuerpflichtig','19',70,1,1),
            ('Geschenke bis 50 € je Person und Jahr','Ausgabe','Geschenke','Steuerpflichtig','19',100,1,1),
            ('Geschenke über 50 €','Ausgabe','Geschenke','Ohne','0',0,0,1),
            ('Fortbildung und Fachliteratur','Ausgabe','Fortbildung','Steuerpflichtig','19',100,1,1),
            ('Steuerberatung und Recht','Ausgabe','Beratung','Steuerpflichtig','19',100,1,1),
            ('Versicherungen, Beiträge, Gebühren','Ausgabe','BeitraegeVersicherungen','Ohne','0',100,1,1),
            ('Miete und Leasing von Geräten','Ausgabe','MieteBeweglich','Steuerpflichtig','19',100,1,1),
            ('Reparatur und Wartung','Ausgabe','Instandhaltung','Steuerpflichtig','19',100,1,1),
            ('Porto, Verpackung, Transport','Ausgabe','VerpackungTransport','Steuerpflichtig','19',100,1,1),
            ('Kfz-Leasing','Ausgabe','KfzLeasing','Steuerpflichtig','19',100,1,1),
            ('Kfz-Steuer und -Versicherung','Ausgabe','KfzSteuerVersicherung','Ohne','0',100,1,1),
            ('Tanken, Reparatur, Parken','Ausgabe','KfzSonstige','Steuerpflichtig','19',100,1,1),
            ('Fahrten mit dem Privatwagen','Ausgabe','KfzFahrtenPrivatwagen','Ohne','0',100,0,1),
            ('Häusliches Arbeitszimmer','Ausgabe','Arbeitszimmer','Ohne','0',100,0,1),
            ('Löhne und Sozialabgaben','Ausgabe','Personal','Ohne','0',100,0,1),
            ('Kontoführung und Zahlungsgebühren','Ausgabe','Uebrige','Ohne','0',100,1,1),
            ('Zinsen','Ausgabe','Schuldzinsen','Ohne','0',100,1,1),
            ('Abschreibung beweglicher Anlagen','Ausgabe','AfaBeweglich','Ohne','0',100,0,1),
            ('Umsatzsteuer-Zahlung ans Finanzamt','Ausgabe','UmsatzsteuerZahlung','Ohne','0',100,0,1),
            ('Gewerbesteuer','Ausgabe','Gewerbesteuer','Ohne','0',0,0,1),
            ('Bußgelder und nicht Abziehbares','Ausgabe','NichtAbziehbar','Ohne','0',0,0,1),
            ('Sonstige Ausgaben','Ausgabe','Uebrige','Steuerpflichtig','19',100,1,1);
        """,
        // 3: Rechnungen
        """
        CREATE TABLE rechnung(
            id INTEGER PRIMARY KEY, nummer TEXT UNIQUE, datum TEXT NOT NULL, kontakt_id INTEGER REFERENCES kontakt(id), inhalt TEXT NOT NULL,
            fest INTEGER NOT NULL DEFAULT 0, storno_von INTEGER UNIQUE REFERENCES rechnung(id), beleg_id TEXT REFERENCES beleg(id),
            ausgebucht_cent INTEGER NOT NULL DEFAULT 0, ausgebucht_am TEXT,
            CHECK(fest=0 OR (nummer IS NOT NULL AND beleg_id IS NOT NULL))) STRICT;
        CREATE TRIGGER rechnung_fest_1 BEFORE UPDATE OF id, nummer, datum, kontakt_id, inhalt, fest, storno_von, beleg_id ON rechnung WHEN OLD.fest=1 BEGIN SELECT RAISE(ABORT, 'Diese Rechnung ist festgeschrieben. Sie lässt sich nur noch stornieren.'); END;
        CREATE TRIGGER rechnung_fest_2 BEFORE DELETE ON rechnung WHEN OLD.fest=1 BEGIN SELECT RAISE(ABORT, 'Diese Rechnung ist festgeschrieben. Sie lässt sich nur noch stornieren.'); END;
        CREATE INDEX buchung_rechnung ON buchung(rechnung_id);
        CREATE TABLE nummernkreis(geraet TEXT PRIMARY KEY, kuerzel TEXT NOT NULL UNIQUE) STRICT;
        CREATE TABLE nummernstand(kuerzel TEXT NOT NULL REFERENCES nummernkreis(kuerzel), jahr INTEGER NOT NULL, letzte INTEGER NOT NULL, PRIMARY KEY(kuerzel, jahr)) STRICT;
        """,
        // 4: Kontoumsätze aus CSV-Dateien
        """
        CREATE TABLE bankumsatz(
            id INTEGER PRIMARY KEY, geldkonto_id INTEGER NOT NULL REFERENCES geldkonto(id) ON DELETE CASCADE, tag TEXT NOT NULL, betrag_cent INTEGER NOT NULL,
            partner TEXT NOT NULL, iban TEXT NOT NULL, zweck TEXT NOT NULL, laufend INTEGER NOT NULL,
            buchung_id INTEGER REFERENCES buchung(id) ON DELETE SET NULL, ignoriert INTEGER NOT NULL DEFAULT 0,
            UNIQUE(geldkonto_id, tag, betrag_cent, partner, iban, zweck, laufend)) STRICT;
        CREATE INDEX bankumsatz_buchung ON bankumsatz(buchung_id);
        """,
        // 5: Anlagenverzeichnis
        """
        CREATE TABLE anlage(
            id INTEGER PRIMARY KEY, name TEXT NOT NULL, art TEXT NOT NULL, methode TEXT NOT NULL, angeschafft_am TEXT NOT NULL, kosten_cent INTEGER NOT NULL,
            jahre INTEGER NOT NULL, prozent TEXT NOT NULL, uebernommen_bis INTEGER, abgeschrieben_cent INTEGER NOT NULL, abgang_am TEXT,
            buchung_id INTEGER REFERENCES buchung(id) ON DELETE SET NULL, notiz TEXT NOT NULL) STRICT;
        CREATE INDEX anlage_buchung ON anlage(buchung_id);
        INSERT INTO kategorie(name, richtung, posten, steuerfall, satz, abzug_prozent, vorsteuer, aktiv) VALUES
            ('Anschaffung von Anlagegütern über 800 €','Ausgabe','Anlagekauf','Steuerpflichtig','19',100,1,1);
        """,
        // 6: Angebote und Mahnungen
        """
        CREATE TABLE angebot(
            id INTEGER PRIMARY KEY, nummer TEXT UNIQUE, datum TEXT NOT NULL, kontakt_id INTEGER REFERENCES kontakt(id), inhalt TEXT NOT NULL,
            fest INTEGER NOT NULL DEFAULT 0, beleg_id TEXT REFERENCES beleg(id), antwort TEXT, rechnung_id INTEGER REFERENCES rechnung(id) ON DELETE SET NULL,
            CHECK(fest=0 OR (nummer IS NOT NULL AND beleg_id IS NOT NULL))) STRICT;
        CREATE TRIGGER angebot_fest_1 BEFORE UPDATE OF id, nummer, datum, kontakt_id, inhalt, fest, beleg_id ON angebot WHEN OLD.fest=1 BEGIN SELECT RAISE(ABORT, 'Dieses Angebot ist ausgestellt und lässt sich nicht mehr ändern.'); END;
        CREATE TRIGGER angebot_fest_2 BEFORE DELETE ON angebot WHEN OLD.fest=1 BEGIN SELECT RAISE(ABORT, 'Dieses Angebot ist ausgestellt und bleibt erhalten.'); END;
        CREATE TABLE mahnung(
            id INTEGER PRIMARY KEY, rechnung_id INTEGER NOT NULL REFERENCES rechnung(id), stufe INTEGER NOT NULL, datum TEXT NOT NULL, frist TEXT NOT NULL,
            offen_cent INTEGER NOT NULL, gebuehr_cent INTEGER NOT NULL, zinsen_cent INTEGER NOT NULL, text TEXT NOT NULL, beleg_id TEXT NOT NULL REFERENCES beleg(id)) STRICT;
        CREATE INDEX mahnung_rechnung ON mahnung(rechnung_id);
        CREATE TRIGGER mahnung_fest_1 BEFORE UPDATE ON mahnung BEGIN SELECT RAISE(ABORT, 'Eine Mahnung lässt sich nicht mehr ändern.'); END;
        CREATE TRIGGER mahnung_fest_2 BEFORE DELETE ON mahnung BEGIN SELECT RAISE(ABORT, 'Eine Mahnung bleibt erhalten.'); END;
        CREATE VIEW eigenes_dokument AS SELECT beleg_id FROM rechnung WHERE beleg_id IS NOT NULL UNION ALL SELECT beleg_id FROM angebot WHERE beleg_id IS NOT NULL UNION ALL SELECT beleg_id FROM mahnung;
        """,
        // 7: Text der Belege für die Suche, jederzeit aus dem Original wiederherstellbar
        "CREATE TABLE beleg_text(beleg_id TEXT PRIMARY KEY REFERENCES beleg(id) ON DELETE CASCADE, text TEXT NOT NULL) STRICT;",
    ];
}
