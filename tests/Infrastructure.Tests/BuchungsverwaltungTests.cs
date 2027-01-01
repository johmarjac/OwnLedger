using OwnLedger.Application;
using OwnLedger.Application.Buchen;
using OwnLedger.Application.Tresor;
using OwnLedger.Domain.Buchen;
using OwnLedger.Domain.Stammdaten;
using OwnLedger.Domain.Steuern;
using OwnLedger.Infrastructure.Buchen;
using OwnLedger.Infrastructure.Daten;
using OwnLedger.Infrastructure.Stammdaten;

namespace OwnLedger.Infrastructure.Tests;

/// <summary>Offener Tresor mit einem Geldkonto und den mitgelieferten Kategorien.</summary>
internal sealed class Testbuch : IDisposable
{
    private readonly string _ordner = Directory.CreateTempSubdirectory("ownledger").FullName;

    public Testbuch()
    {
        Datenbank.Oeffnen(Path.Combine(_ordner, "buch.db"), Datenschluessel.Zufaellig(), "Testgerät");
        Stammdaten = new(Datenbank);
        Buchungen = new(Datenbank);
        Belege = new(Datenbank, Speicher);
        Bank = Stammdaten.Speichern(new Geldkonto(0, "Bank", Geldkontoart.Bank, "", new(100_000), new(2026, 1, 1)));
    }

    public Datenbank Datenbank { get; } = new();
    public Belegspeicher Speicher { get; } = new();
    public Stammdatenverwaltung Stammdaten { get; }
    public Buchungsverwaltung Buchungen { get; }
    public Belegverwaltung Belege { get; }
    public long Bank { get; }

    public long Kategorie(string name) => Stammdaten.Kategorien().Single(k => k.Name == name).Id;

    public Buchung Neu(Buchungsart art, string tag, string text, long cent, string kategorie, Steuerfall fall = Steuerfall.Steuerpflichtig, decimal satz = 19, int privat = 0) =>
        new(0, art, DateOnly.Parse(tag, null), text, [new(Kategorie(kategorie), null, new(cent), fall, satz, Steuerrechnung.Fuer(fall, new(cent), satz), privat)], Bank);

    public long Saldo(long? konto = null, DateOnly? bis = null) => Stammdaten.Kontostaende(bis).Single(k => k.Konto.Id == (konto ?? Bank)).Saldo.Cent;

    public void Dispose()
    {
        Assert.Empty(Datenbank.Pruefen());
        Assert.Null(new Aenderungsprotokoll(Datenbank).ErsterFehler());
        Datenbank.Dispose();
        Directory.Delete(_ordner, true);
    }

    internal sealed class Belegspeicher : IBelegspeicher
    {
        public Dictionary<Guid, byte[]> Dateien { get; } = [];

        public Belegablage Ablegen(byte[] original)
        {
            var id = Guid.NewGuid();
            Dateien[id] = original;
            return new(id, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(original)), original.Length);
        }

        public byte[] Lesen(Guid id, string pruefsumme) => Dateien[id];
        public bool Vorhanden(Guid id) => true;
        public Belegpruefung Pruefen(IReadOnlyDictionary<Guid, string> erwartet) => new([], [], []);
        public void Loeschen(Guid id) => Dateien.Remove(id);
    }
}

public class BuchungsverwaltungTests
{
    [Fact]
    public void BuchungKommtVollstaendigZurueck()
    {
        using var t = new Testbuch();
        var kontakt = t.Stammdaten.Speichern(new Kontakt(0, "Müller GmbH", false, true));
        var bereich = t.Stammdaten.Speichern(new Geschaeftsbereich(0, "Werkstatt"));
        var b = new Buchung(0, Buchungsart.Ausgabe, new(2026, 1, 3), "Einkauf", [
            new(t.Kategorie("Waren und Material"), bereich, new(11900), Steuerfall.Steuerpflichtig, 19, new(1900), 20),
            new(t.Kategorie("Reisekosten"), null, new(1070), Steuerfall.Steuerpflichtig, 7, new(70)),
        ], t.Bank, null, kontakt, new(2025, 12, 30), new(2025, 12, 29), "R-17", 2025);
        var id = t.Buchungen.Speichern(b);
        var gelesen = t.Buchungen.Lesen(id);
        Assert.Equal(b.Positionen, gelesen.Positionen);
        Assert.Equal(b with { Id = id, Positionen = gelesen.Positionen }, gelesen);
        var ausAllen = Assert.Single(t.Buchungen.Alle());
        Assert.Equal(b.Positionen, ausAllen.Positionen);
        Assert.Equal(gelesen, ausAllen with { Positionen = gelesen.Positionen });
        var zeile = Assert.Single(t.Buchungen.Suchen(new()));
        Assert.Equal("Reisekosten + Waren und Material", string.Join(" + ", zeile.Kategorie.Split(" + ").Order()));
        Assert.Equal(("Müller GmbH", "Bank", -12970L), (zeile.Kontakt, zeile.Konto, zeile.Wirkung.Cent));
    }

    [Fact]
    public void SaldenAllerArten()
    {
        using var t = new Testbuch();
        var kasse = t.Stammdaten.Speichern(new Geldkonto(0, "Kasse", Geldkontoart.Kasse, "", new(5000), new(2026, 1, 1)));
        t.Buchungen.Speichern(t.Neu(Buchungsart.Einnahme, "2026-01-10", "Auftrag", 119_00, "Dienstleistungen"));
        t.Buchungen.Speichern(t.Neu(Buchungsart.Ausgabe, "2026-01-11", "Papier", 20_00, "Bürobedarf und Arbeitsmittel"));
        Position ohne(long cent) => new(null, null, new(cent), Steuerfall.Ohne, 0, default);
        t.Buchungen.Speichern(new Buchung(0, Buchungsart.Privatentnahme, new(2026, 1, 12), "Entnahme", [ohne(50_00)], t.Bank));
        t.Buchungen.Speichern(new Buchung(0, Buchungsart.Privateinlage, new(2026, 1, 13), "Einlage", [ohne(7_00)], kasse));
        t.Buchungen.Speichern(new Buchung(0, Buchungsart.Umbuchung, new(2026, 1, 14), "Abhebung", [ohne(100_00)], t.Bank, kasse));
        // Unbezahltes zählt noch nicht.
        var offen = t.Buchungen.Speichern(t.Neu(Buchungsart.Ausgabe, "2026-01-15", "offen", 500_00, "Werbung") with { Datum = null, GeldkontoId = null, Belegdatum = new(2026, 1, 15) });
        Assert.Equal((949_00L, 157_00L), (t.Saldo(), t.Saldo(kasse)));
        Assert.Equal(1099_00, t.Saldo(bis: new(2026, 1, 11)));
        Assert.Single(t.Buchungen.Suchen(new(NurOffene: true)));
        t.Buchungen.Bezahlen(offen, new(2026, 2, 1), t.Bank);
        Assert.Equal(449_00, t.Saldo());
        Assert.Throws<FachlicherFehler>(() => t.Buchungen.Bezahlen(offen, new(2026, 2, 1), t.Bank));
    }

    [Fact]
    public void FestgeschriebenesLaesstSichNurStornieren()
    {
        using var t = new Testbuch();
        var id = t.Buchungen.Speichern(t.Neu(Buchungsart.Einnahme, "2026-01-10", "Auftrag", 119_00, "Dienstleistungen"));
        var spaeter = t.Buchungen.Speichern(t.Neu(Buchungsart.Einnahme, "2026-02-10", "Später", 10_00, "Dienstleistungen"));
        t.Buchungen.Speichern(t.Buchungen.Lesen(id) with { Text = "Auftrag 2" });
        Assert.Equal(1, t.Buchungen.Festschreiben(new(2026, 1, 31)));
        var fest = t.Buchungen.Lesen(id);
        Assert.True(fest.Fest);
        Assert.Throws<FachlicherFehler>(() => t.Buchungen.Speichern(fest with { Text = "anders" }));
        Assert.Throws<FachlicherFehler>(() => t.Buchungen.Speichern(fest with { Text = "anders", Fest = false }));
        Assert.Throws<FachlicherFehler>(() => t.Buchungen.Loeschen(id));
        Assert.Throws<FachlicherFehler>(() => t.Datenbank.Schreiben(a => a.Ausfuehren("UPDATE position SET betrag_cent=1 WHERE buchung_id=$id", ("$id", id))));
        Assert.Throws<FachlicherFehler>(() => t.Datenbank.Schreiben(a => a.Ausfuehren("DELETE FROM position WHERE buchung_id=$id", ("$id", id))));

        var storno = t.Buchungen.Stornieren(id);
        Assert.Equal(storno, t.Buchungen.Lesen(id).StorniertDurch);
        Assert.Equal(1010_00, t.Saldo());
        Assert.Throws<FachlicherFehler>(() => t.Buchungen.Stornieren(id));
        Assert.Throws<FachlicherFehler>(() => t.Buchungen.Stornieren(storno));
        t.Buchungen.Loeschen(spaeter);
        Assert.Equal(1000_00, t.Saldo());
        Assert.Contains(new Aenderungsprotokoll(t.Datenbank).Lesen(), e => e.Vorgang == "gelöscht" && e.Inhalt.Contains("Später"));
    }

    [Fact]
    public void SucheUndFilter()
    {
        using var t = new Testbuch();
        t.Buchungen.Speichern(t.Neu(Buchungsart.Einnahme, "2026-01-10", "Übersetzung", 1190_00, "Dienstleistungen"));
        t.Buchungen.Speichern(t.Neu(Buchungsart.Ausgabe, "2026-02-10", "Druckerpapier", 23_80, "Bürobedarf und Arbeitsmittel"));
        string[] suche(Buchungsfilter f) => [.. t.Buchungen.Suchen(f).Select(z => z.Text)];
        Assert.Equal(["Druckerpapier", "Übersetzung"], suche(new()));
        Assert.Equal(["Übersetzung"], suche(new(Suche: "über dienst")));
        Assert.Equal(["Übersetzung"], suche(new(Suche: "1.190,00")));
        Assert.Equal(["Druckerpapier"], suche(new(Suche: "23,80")));
        Assert.Empty(suche(new(Suche: "%")));
        Assert.Equal(["Druckerpapier"], suche(new(Von: new(2026, 2, 1))));
        Assert.Equal(["Übersetzung"], suche(new(Bis: new(2026, 1, 31), Art: Buchungsart.Einnahme)));
        Assert.Equal(["Druckerpapier"], suche(new(KategorieId: t.Kategorie("Bürobedarf und Arbeitsmittel"))));
    }

    [Fact]
    public void UnzulaessigesWirdAbgelehntUndAendertNichts()
    {
        using var t = new Testbuch();
        Assert.Throws<FachlicherFehler>(() => t.Buchungen.Speichern(t.Neu(Buchungsart.Einnahme, "2026-01-10", "falsche Kategorie", 100, "Werbung")));
        Assert.Throws<FachlicherFehler>(() => t.Buchungen.Speichern(t.Neu(Buchungsart.Einnahme, "2026-01-10", "", 100, "Dienstleistungen")));
        Assert.Empty(t.Buchungen.Suchen(new()));
    }

    [Fact]
    public void WiederholungenWerdenEinzelnGebucht()
    {
        using var t = new Testbuch();
        var id = t.Buchungen.Speichern(new Wiederholung(0, t.Neu(Buchungsart.Ausgabe, "2026-01-31", "Miete", 500_00, "Miete für Geschäftsräume", Steuerfall.Ohne, 0), Rhythmus.Monatlich, new(2026, 1, 31), new(2026, 3, 31), 0));
        Assert.Equal(new(2026, 1, 31), t.Buchungen.Lesen(t.Buchungen.TerminBuchen(id)).Datum);
        t.Buchungen.TerminUeberspringen(id);
        Assert.Equal(new(2026, 3, 31), t.Buchungen.Lesen(t.Buchungen.TerminBuchen(id)).Datum);
        Assert.Throws<FachlicherFehler>(() => t.Buchungen.TerminBuchen(id));
        Assert.Equal(2, t.Buchungen.Suchen(new()).Count);
        // Ein Konto, das nur noch in einer Wiederholung steckt, darf nicht verschwinden.
        var konto = t.Stammdaten.Speichern(new Geldkonto(0, "Zweitkonto", Geldkontoart.Bank, "", default, new(2026, 1, 1)));
        var w = t.Buchungen.Wiederholungen()[0];
        t.Buchungen.Speichern(w with { Vorlage = w.Vorlage with { GeldkontoId = konto } });
        Assert.False(t.Stammdaten.Entfernen(t.Stammdaten.Geldkonten().Single(k => k.Id == konto)));
        t.Buchungen.WiederholungLoeschen(id);
        Assert.True(t.Stammdaten.Entfernen(t.Stammdaten.Geldkonten().Single(k => k.Id == konto)));
    }

    [Fact]
    public void BelegeZuordnenLoesenUndSchuetzen()
    {
        using var t = new Testbuch();
        var pdf = "%PDF-1.7 Test"u8.ToArray();
        var beleg = t.Belege.Aufnehmen("rechnung.pdf", pdf);
        Assert.Equal(beleg.Id, t.Belege.Aufnehmen("kopie.pdf", pdf).Id);
        Assert.Single(t.Speicher.Dateien);
        Assert.Throws<FachlicherFehler>(() => t.Belege.Aufnehmen("programm.pdf", "MZ..."u8.ToArray()));
        var b = t.Buchungen.Speichern(t.Neu(Buchungsart.Ausgabe, "2026-01-10", "Papier", 20_00, "Bürobedarf und Arbeitsmittel"));
        Assert.Single(t.Buchungen.Suchen(new(NurOhneBeleg: true)));
        t.Belege.Zuordnen(beleg.Id, b);
        t.Belege.Zuordnen(beleg.Id, b);
        Assert.Empty(t.Buchungen.Suchen(new(NurOhneBeleg: true)));
        Assert.Empty(t.Belege.Suchen(nurOhneBuchung: true));
        Assert.Equal([b], Assert.Single(t.Belege.ZuBuchung(b)).Buchungen);
        Assert.Throws<FachlicherFehler>(() => t.Belege.Loeschen(beleg.Id));
        t.Belege.Beschreiben(beleg.Id, "Papierrechnung", new(2026, 1, 9), "Büro");
        Assert.Single(t.Belege.Suchen("papier 09.01.2026"));
        t.Belege.Loesen(beleg.Id, b);
        t.Belege.Zuordnen(beleg.Id, b);
        t.Buchungen.Festschreiben(new(2026, 1, 31));
        Assert.Throws<FachlicherFehler>(() => t.Belege.Loesen(beleg.Id, b));
        Assert.Throws<FachlicherFehler>(() => t.Datenbank.Schreiben(a => a.Ausfuehren("UPDATE beleg SET pruefsumme='x'")));
        Assert.Equal(pdf, t.Belege.Inhalt(beleg));
        var frei = t.Belege.Aufnehmen("daten.xml", "\uFEFF<?xml version='1.0'?><a/>"u8.ToArray());
        Assert.True(frei.IstXml);
        t.Belege.Loeschen(frei.Id);
        Assert.Single(t.Belege.Suchen());
        Assert.Equal(2, t.Speicher.Dateien.Count);
    }

    [Fact]
    public void Stammdaten()
    {
        using var t = new Testbuch();
        var s = t.Stammdaten;
        Assert.Throws<FachlicherFehler>(() => s.Speichern(new Unternehmen("Test", Iban: "DE00")));
        s.Speichern(new Unternehmen("Test", Iban: "DE89 3704 0044 0532 0130 00"));
        Assert.Equal("DE89370400440532013000", s.Unternehmen().Iban);
        s.Speichern(new Steuerstatus(new(2026, 1, 1), Besteuerung.Kleinunternehmer, Versteuerungsart.Ist, Voranmeldung.Keine));
        Assert.Throws<FachlicherFehler>(() => s.SteuerstatusLoeschen(new(2026, 1, 1)));
        s.Speichern(new Steuerstatus(new(2026, 1, 1), Besteuerung.Regelbesteuerung, Versteuerungsart.Soll, Voranmeldung.Monatlich));
        Assert.Equal(Versteuerungsart.Soll, Assert.Single(s.Steuerstatus()).Versteuerung);

        var id = s.Speichern(new Kontakt(0, "Kunde", true, false, UstId: "de 136695976"));
        var kontakt = s.Kontakte().Single();
        Assert.Equal((id, "DE136695976"), (kontakt.Id, kontakt.UstId));
        t.Buchungen.Speichern(t.Neu(Buchungsart.Einnahme, "2026-01-10", "x", 100, "Dienstleistungen") with { KontaktId = id });
        Assert.False(s.Entfernen(kontakt));
        Assert.False(s.Kontakte().Single().Aktiv);

        var kategorie = s.Kategorien().Single(k => k.Name == "Dienstleistungen");
        s.Speichern(kategorie with { AbzugProzent = 50 });
        t.Buchungen.Festschreiben(new(2026, 12, 31));
        Assert.Throws<FachlicherFehler>(() => s.Speichern(kategorie with { Posten = EurPosten.AnlagenVerkauf }));
        s.Speichern(kategorie with { Name = "Beratung", AbzugProzent = 50 });
        Assert.Throws<FachlicherFehler>(() => s.Speichern(new Kategorie(0, "x", Buchungsrichtung.Ausgabe, EurPosten.Betriebseinnahmen)));
    }

    [Fact]
    public void MitgelieferteKategorienPassenZusammen()
    {
        using var t = new Testbuch();
        var alle = t.Stammdaten.Kategorien();
        Assert.Equal(alle.Count, alle.Select(k => k.Name).Distinct().Count());
        foreach (var k in alle)
        {
            Assert.Equal(k.Richtung == Buchungsrichtung.Einnahme, k.Posten <= EurPosten.UmsatzsteuerErstattung);
            Assert.True(k.Richtung == Buchungsrichtung.Einnahme ? k.Steuerfall.ErlaubtBeiEinnahme() : k.Steuerfall.ErlaubtBeiAusgabe());
        }
        // Jeder Posten ist erreichbar, außer denen, die erst mit dem Anlagenmodul entstehen.
        EurPosten[] spaeter = [EurPosten.AfaUnbeweglich, EurPosten.AfaImmateriell, EurPosten.Sammelposten, EurPosten.Restbuchwert];
        Assert.Equal(Enum.GetValues<EurPosten>().Except(spaeter).Order(), alle.Select(k => k.Posten).Distinct().Order());
    }

    [Fact]
    public void AlterStandWirdOhneVerlustAngehoben()
    {
        var pfad = Path.Combine(Directory.CreateTempSubdirectory("ownledger").FullName, "buch.db");
        var schluessel = Datenschluessel.Zufaellig();
        using (var alt = new Datenbank(Migrationen.Alle[..1]))
        {
            alt.Oeffnen(pfad, schluessel, "alt");
            alt.Schreiben(a => a.Protokollieren("angelegt", "test", 1, "bleibt"));
        }
        using (var neu = new Datenbank())
        {
            neu.Oeffnen(pfad, schluessel, "neu");
            Assert.Equal("bleibt", new Aenderungsprotokoll(neu).Lesen().Single().Inhalt);
            Assert.Null(new Aenderungsprotokoll(neu).ErsterFehler());
            Assert.NotEmpty(new Stammdatenverwaltung(neu).Kategorien());
            Assert.Empty(neu.Pruefen());
        }
        Directory.Delete(Path.GetDirectoryName(pfad)!, true);
    }
}
