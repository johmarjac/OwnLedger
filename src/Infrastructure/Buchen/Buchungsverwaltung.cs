using OwnLedger.Application;
using OwnLedger.Application.Buchen;
using OwnLedger.Domain.Buchen;
using OwnLedger.Domain.Steuern;
using OwnLedger.Infrastructure.Daten;

namespace OwnLedger.Infrastructure.Buchen;

public sealed class Buchungsverwaltung(Datenbank datenbank) : IBuchungen
{
    private const string Spalten = """
        SELECT b.id, b.art, b.datum, b.text, b.geldkonto_id, b.gegenkonto_id, b.kontakt_id, b.belegdatum, b.leistungsdatum, b.belegnummer, b.eur_jahr,
               b.fest, b.storno_von, s.id, b.rechnung_id
        FROM buchung b LEFT JOIN buchung s ON s.storno_von=b.id
        """;

    public IReadOnlyList<Buchungszeile> Suchen(Buchungsfilter f) => datenbank.Lesen(a => a.Liste("""
        SELECT b.id, b.art, coalesce(b.datum, b.belegdatum) tag, b.datum IS NOT NULL, b.text,
               coalesce((SELECT group_concat(name, ' + ') FROM (SELECT DISTINCT k.name FROM position p JOIN kategorie k ON k.id=p.kategorie_id WHERE p.buchung_id=b.id)), ''),
               coalesce(ko.name, ''), coalesce(g.name, ''), (SELECT sum(betrag_cent) FROM position WHERE buchung_id=b.id),
               (SELECT count(*) FROM beleg_buchung WHERE buchung_id=b.id) belege, b.fest, b.storno_von IS NOT NULL, EXISTS(SELECT 1 FROM buchung s WHERE s.storno_von=b.id)
        FROM buchung b LEFT JOIN kontakt ko ON ko.id=b.kontakt_id LEFT JOIN geldkonto g ON g.id=b.geldkonto_id
        WHERE ($von IS NULL OR tag >= $von) AND ($bis IS NULL OR tag <= $bis) AND ($art IS NULL OR b.art=$art)
          AND ($konto IS NULL OR b.geldkonto_id=$konto OR b.gegenkonto_id=$konto) AND ($kontakt IS NULL OR b.kontakt_id=$kontakt)
          AND ($kategorie IS NULL OR EXISTS(SELECT 1 FROM position p WHERE p.buchung_id=b.id AND p.kategorie_id=$kategorie))
          AND ($offen=0 OR b.datum IS NULL) AND ($ohne_beleg=0 OR (belege=0 AND b.art IN ('Einnahme','Ausgabe') AND b.storno_von IS NULL AND NOT EXISTS(SELECT 1 FROM buchung s WHERE s.storno_von=b.id)))
        ORDER BY tag DESC, b.id DESC
        """,
        r => new Buchungszeile(r.GetInt64(0), r.Aufzaehlung<Buchungsart>(1), r.Tag(2), r.Ja(3), r.GetString(4), r.GetString(5), r.GetString(6), r.GetString(7), r.Betrag(8),
            r.GetInt32(9), r.Ja(10), r.Ja(11), r.Ja(12)),
        ("$von", f.Von), ("$bis", f.Bis), ("$art", f.Art), ("$konto", f.GeldkontoId), ("$kontakt", f.KontaktId), ("$kategorie", f.KategorieId), ("$offen", f.NurOffene), ("$ohne_beleg", f.NurOhneBeleg)))
        // SQLite kennt bei LIKE keine Groß- und Kleinschreibung für Umlaute, deshalb hier.
        .Where(z => Suchtext.Passt(f.Suche, z.Text, z.Kategorie, z.Kontakt, Suchtext.Betrag(z.Betrag))).ToList();

    public Buchung Lesen(long id) => datenbank.Lesen(a => Lesen(a, id));

    public IReadOnlyList<Buchung> Alle() => datenbank.Lesen(a =>
    {
        var positionen = a.Liste("SELECT buchung_id, kategorie_id, bereich_id, betrag_cent, steuerfall, satz, steuer_cent, privat_prozent FROM position ORDER BY buchung_id, nr", r => (Id: r.GetInt64(0), Position: Position(r, 1))).ToLookup(p => p.Id, p => p.Position);
        return a.Liste(Spalten + " ORDER BY coalesce(b.datum, b.belegdatum), b.id", r => Buchung(r, [.. positionen[r.GetInt64(0)]]));
    });

    public long Speichern(Buchung buchung) => datenbank.Schreiben(a =>
    {
        if (buchung.StornoVon is not null || buchung.Fest) throw new FachlicherFehler("Diese Buchung ist festgeschrieben. Sie lässt sich nur noch stornieren.");
        if (buchung.Id != 0)
        {
            var alt = Lesen(a, buchung.Id);
            if (alt.RechnungId is not null) throw new FachlicherFehler("Diese Buchung ist die Zahlung einer Rechnung. Ändere sie bitte dort.");
        }
        return Ablegen(a, buchung);
    });

    public void Loeschen(long id) => datenbank.Schreiben(a =>
    {
        var alt = Lesen(a, id);
        a.Ausfuehren("DELETE FROM buchung WHERE id=$id", ("$id", id));
        a.Protokollieren("gelöscht", "buchung", id, Werte.AlsJson(alt));
    });

    public long Stornieren(long id) => datenbank.Schreiben(a =>
    {
        var alt = Lesen(a, id);
        if (alt.StornoVon is not null) throw new FachlicherFehler("Eine Stornobuchung lässt sich nicht stornieren. Erfasse die Buchung einfach neu.");
        if (alt.StorniertDurch is not null) throw new FachlicherFehler("Diese Buchung ist bereits storniert.");
        if (alt.Datum is null) throw new FachlicherFehler("Eine unbezahlte Ausgabe kannst du löschen.");
        if (!alt.Fest) FestSetzen(a, id);
        var gegen = Ablegen(a, alt.Storno());
        a.Ausfuehren("INSERT INTO beleg_buchung SELECT beleg_id, $neu FROM beleg_buchung WHERE buchung_id=$alt AND $rechnung IS NOT NULL", ("$neu", gegen), ("$alt", id), ("$rechnung", alt.RechnungId));
        return gegen;
    });

    public int Festschreiben(DateOnly bis) => datenbank.Schreiben(a =>
    {
        var ids = a.Liste("SELECT id FROM buchung WHERE fest=0 AND datum <= $bis ORDER BY id", r => r.GetInt64(0), ("$bis", bis));
        foreach (var id in ids) FestSetzen(a, id);
        return ids.Count;
    });

    public void Bezahlen(long id, DateOnly tag, long geldkontoId) => datenbank.Schreiben(a =>
    {
        var alt = Lesen(a, id);
        if (alt.Datum is not null) throw new FachlicherFehler("Diese Ausgabe ist schon bezahlt.");
        Ablegen(a, alt with { Datum = tag, GeldkontoId = geldkontoId });
    });

    public IReadOnlyList<Wiederholung> Wiederholungen() => datenbank.Lesen(a => a.Liste("SELECT id, vorlage, rhythmus, beginn, ende, gebucht FROM wiederholung ORDER BY id", Wiederholung));

    public long Speichern(Wiederholung w) => datenbank.Schreiben(a =>
    {
        Pruefen(w.BuchungAm(w.Beginn));
        if (w.Ende < w.Beginn) throw new FachlicherFehler("Das Ende liegt vor dem ersten Termin.");
        (string, object?)[] werte = [("$v", Werte.AlsJson(w.Vorlage)), ("$r", w.Rhythmus), ("$b", w.Beginn), ("$e", w.Ende), ("$g", w.Gebucht)];
        var id = w.Id;
        if (id == 0) id = a.Einfuegen("INSERT INTO wiederholung(vorlage, rhythmus, beginn, ende, gebucht) VALUES($v,$r,$b,$e,$g)", werte);
        else a.Ausfuehren("UPDATE wiederholung SET vorlage=$v, rhythmus=$r, beginn=$b, ende=$e, gebucht=$g WHERE id=$id", [.. werte, ("$id", id)]);
        a.Protokollieren(w.Id == 0 ? "angelegt" : "geändert", "wiederholung", id, Werte.AlsJson(w));
        return id;
    });

    public void WiederholungLoeschen(long id) => datenbank.Schreiben(a =>
    {
        a.Ausfuehren("DELETE FROM wiederholung WHERE id=$id", ("$id", id));
        a.Protokollieren("gelöscht", "wiederholung", id, "");
    });

    public long TerminBuchen(long id) => datenbank.Schreiben(a =>
    {
        var w = Weiterruecken(a, id);
        return Ablegen(a, w.BuchungAm(w.NaechsterTermin));
    });

    public void TerminUeberspringen(long id) => datenbank.Schreiben(a =>
    {
        var w = Weiterruecken(a, id);
        a.Protokollieren("übersprungen", "wiederholung", id, w.NaechsterTermin.ToString("yyyy-MM-dd", null));
    });

    /// <summary>Speichert ohne Rücksicht auf die Herkunft, auch für Zahlungen von Rechnungen.</summary>
    internal static long Ablegen(Arbeit a, Buchung b)
    {
        Pruefen(b);
        var richtung = b.Art == Buchungsart.Einnahme ? "Einnahme" : "Ausgabe";
        if (b.IstBetrieblich && b.Positionen.Any(p => a.Wert<string>("SELECT richtung FROM kategorie WHERE id=$id", ("$id", p.KategorieId)) != richtung))
            throw new FachlicherFehler("Die Kategorie passt nicht zur Buchungsart.");
        (string, object?)[] werte =
        [
            ("$art", b.Art), ("$datum", b.Datum), ("$text", b.Text.Trim()), ("$konto", b.GeldkontoId), ("$gegen", b.GegenkontoId), ("$kontakt", b.KontaktId),
            ("$belegdatum", b.Belegdatum), ("$leistung", b.Leistungsdatum), ("$nummer", b.Belegnummer), ("$jahr", b.EurJahr), ("$storno", b.StornoVon), ("$rechnung", b.RechnungId),
        ];
        var id = b.Id;
        if (id == 0)
        {
            id = a.Einfuegen("""
                INSERT INTO buchung(art, datum, text, geldkonto_id, gegenkonto_id, kontakt_id, belegdatum, leistungsdatum, belegnummer, eur_jahr, storno_von, rechnung_id)
                VALUES($art,$datum,$text,$konto,$gegen,$kontakt,$belegdatum,$leistung,$nummer,$jahr,$storno,$rechnung)
                """, werte);
        }
        else
        {
            a.Ausfuehren("""
                UPDATE buchung SET art=$art, datum=$datum, text=$text, geldkonto_id=$konto, gegenkonto_id=$gegen, kontakt_id=$kontakt, belegdatum=$belegdatum,
                    leistungsdatum=$leistung, belegnummer=$nummer, eur_jahr=$jahr, storno_von=$storno, rechnung_id=$rechnung WHERE id=$id
                """, [.. werte, ("$id", id)]);
            a.Ausfuehren("DELETE FROM position WHERE buchung_id=$id", ("$id", id));
        }
        for (var nr = 0; nr < b.Positionen.Count; nr++)
        {
            var p = b.Positionen[nr];
            a.Ausfuehren("INSERT INTO position VALUES($b,$nr,$kategorie,$bereich,$betrag,$fall,$satz,$steuer,$privat)",
                ("$b", id), ("$nr", nr + 1), ("$kategorie", p.KategorieId), ("$bereich", p.BereichId), ("$betrag", p.Betrag.Cent), ("$fall", p.Steuerfall), ("$satz", p.Satz), ("$steuer", p.Steuer.Cent), ("$privat", p.PrivatProzent));
        }
        a.Protokollieren(b.StornoVon is not null ? "storniert" : b.Id == 0 ? "angelegt" : "geändert", "buchung", id, Werte.AlsJson(b with { Id = id }));
        if (b.Fest) FestSetzen(a, id);
        return id;
    }

    internal static Buchung Lesen(Arbeit a, long id)
    {
        var positionen = a.Liste("SELECT kategorie_id, bereich_id, betrag_cent, steuerfall, satz, steuer_cent, privat_prozent FROM position WHERE buchung_id=$id ORDER BY nr", r => Position(r, 0), ("$id", id));
        return a.Liste(Spalten + " WHERE b.id=$id", r => Buchung(r, positionen), ("$id", id)).FirstOrDefault() ?? throw new FachlicherFehler("Diese Buchung gibt es nicht mehr.");
    }

    private static void FestSetzen(Arbeit a, long id)
    {
        a.Ausfuehren("UPDATE buchung SET fest=1 WHERE id=$id", ("$id", id));
        a.Protokollieren("festgeschrieben", "buchung", id, "");
    }

    private static void Pruefen(Buchung b)
    {
        if (b.Pruefen() is { Count: > 0 } fehler) throw new FachlicherFehler(string.Join("\n", fehler));
    }

    /// <summary>Zählt den Termin als erledigt und liefert die Wiederholung im Zustand davor.</summary>
    private static Wiederholung Weiterruecken(Arbeit a, long id)
    {
        var w = a.Liste("SELECT id, vorlage, rhythmus, beginn, ende, gebucht FROM wiederholung WHERE id=$id", Wiederholung, ("$id", id)).FirstOrDefault() ?? throw new FachlicherFehler("Diese Wiederholung gibt es nicht mehr.");
        if (w.Beendet) throw new FachlicherFehler("Diese Wiederholung ist beendet.");
        a.Ausfuehren("UPDATE wiederholung SET gebucht=gebucht+1 WHERE id=$id", ("$id", id));
        return w;
    }

    private static Wiederholung Wiederholung(Microsoft.Data.Sqlite.SqliteDataReader r) =>
        new(r.GetInt64(0), Werte.AusJson<Buchung>(r.GetString(1)), r.Aufzaehlung<Rhythmus>(2), r.Tag(3), r.TagOderNull(4), r.GetInt32(5));

    private static Position Position(Microsoft.Data.Sqlite.SqliteDataReader r, int i) =>
        new(r.ZahlOderNull(i), r.ZahlOderNull(i + 1), r.Betrag(i + 2), r.Aufzaehlung<Steuerfall>(i + 3), r.Dezimal(i + 4), r.Betrag(i + 5), r.GetInt32(i + 6));

    private static Buchung Buchung(Microsoft.Data.Sqlite.SqliteDataReader r, IReadOnlyList<Position> positionen) =>
        new(r.GetInt64(0), r.Aufzaehlung<Buchungsart>(1), r.TagOderNull(2), r.GetString(3), positionen, r.ZahlOderNull(4), r.ZahlOderNull(5), r.ZahlOderNull(6),
            r.TagOderNull(7), r.TagOderNull(8), r.GetString(9), (int?)r.ZahlOderNull(10), r.Ja(11), r.ZahlOderNull(12), r.ZahlOderNull(13), r.ZahlOderNull(14));
}
