using OwnLedger.Application;
using OwnLedger.Application.Stammdaten;
using OwnLedger.Domain;
using OwnLedger.Domain.Stammdaten;
using OwnLedger.Domain.Steuern;
using OwnLedger.Infrastructure.Daten;

namespace OwnLedger.Infrastructure.Stammdaten;

public sealed class Stammdatenverwaltung(Datenbank datenbank) : IStammdaten
{
    private const string Unternehmensschluessel = "unternehmen";

    public Unternehmen Unternehmen() =>
        datenbank.Lesen(a => a.Wert<string>("SELECT wert FROM einstellung WHERE schluessel=$s", ("$s", Unternehmensschluessel))) is { } json ? Werte.AusJson<Unternehmen>(json) : new();

    public void Speichern(Unternehmen unternehmen)
    {
        Pflicht(unternehmen.Name, "Bitte gib den Namen des Unternehmens ein.");
        IbanPruefen(unternehmen.Iban);
        UstIdPruefen(unternehmen.UstId);
        var sauber = unternehmen with { Iban = Pruefziffern.OhneLeerzeichen(unternehmen.Iban), UstId = Pruefziffern.OhneLeerzeichen(unternehmen.UstId) };
        datenbank.Schreiben(a =>
        {
            a.Ausfuehren("INSERT INTO einstellung VALUES($s,$w) ON CONFLICT DO UPDATE SET wert=$w", ("$s", Unternehmensschluessel), ("$w", Werte.AlsJson(sauber)));
            a.Protokollieren("geändert", "unternehmen", 1, Werte.AlsJson(sauber));
        });
    }

    public IReadOnlyList<Steuerstatus> Steuerstatus() => datenbank.Lesen(a => a.Liste("SELECT ab, besteuerung, versteuerung, voranmeldung FROM steuerstatus ORDER BY ab",
        r => new Steuerstatus(r.Tag(0), r.Aufzaehlung<Besteuerung>(1), r.Aufzaehlung<Versteuerungsart>(2), r.Aufzaehlung<Voranmeldung>(3))));

    public void Speichern(Steuerstatus status) => datenbank.Schreiben(a =>
    {
        a.Ausfuehren("INSERT INTO steuerstatus VALUES($ab,$b,$v,$m) ON CONFLICT DO UPDATE SET besteuerung=$b, versteuerung=$v, voranmeldung=$m",
            ("$ab", status.Ab), ("$b", status.Besteuerung), ("$v", status.Versteuerung), ("$m", status.Voranmeldung));
        a.Protokollieren("gespeichert", "steuerstatus", status.Ab.ToString("yyyy-MM-dd", null), Werte.AlsJson(status));
    });

    public void SteuerstatusLoeschen(DateOnly ab) => datenbank.Schreiben(a =>
    {
        if (a.Wert<long>("SELECT count(*) FROM steuerstatus") <= 1) throw new FachlicherFehler("Der einzige Steuerstatus lässt sich nicht löschen, nur ändern.");
        a.Ausfuehren("DELETE FROM steuerstatus WHERE ab=$ab", ("$ab", ab));
        a.Protokollieren("gelöscht", "steuerstatus", ab.ToString("yyyy-MM-dd", null), "");
    });

    public IReadOnlyList<Kontakt> Kontakte() => datenbank.Lesen(a => a.Liste(
        "SELECT id, name, ist_kunde, ist_lieferant, zusatz, strasse, plz, ort, land, ust_id, email, telefon, kaeuferreferenz, notiz, aktiv FROM kontakt ORDER BY name COLLATE NOCASE, id",
        r => new Kontakt(r.GetInt64(0), r.GetString(1), r.Ja(2), r.Ja(3), r.GetString(4), r.GetString(5), r.GetString(6), r.GetString(7), r.GetString(8),
            r.GetString(9), r.GetString(10), r.GetString(11), r.GetString(12), r.GetString(13), r.Ja(14))));

    public long Speichern(Kontakt kontakt)
    {
        Pflicht(kontakt.Name, "Bitte gib einen Namen ein.");
        UstIdPruefen(kontakt.UstId);
        if (kontakt.Land.Length != 2 || !kontakt.Land.All(char.IsAsciiLetter)) throw new FachlicherFehler("Bitte gib das Land als zwei Buchstaben an, zum Beispiel DE oder AT.");
        var k = kontakt with { Land = kontakt.Land.ToUpperInvariant(), UstId = Pruefziffern.OhneLeerzeichen(kontakt.UstId) };
        return Ablegen("kontakt", k.Id, k,
            ("name", k.Name.Trim()), ("ist_kunde", k.IstKunde), ("ist_lieferant", k.IstLieferant), ("zusatz", k.Zusatz), ("strasse", k.Strasse), ("plz", k.Plz), ("ort", k.Ort),
            ("land", k.Land), ("ust_id", k.UstId), ("email", k.Email), ("telefon", k.Telefon), ("kaeuferreferenz", k.Kaeuferreferenz), ("notiz", k.Notiz), ("aktiv", k.Aktiv));
    }

    public IReadOnlyList<Kategorie> Kategorien() => datenbank.Lesen(a => a.Liste(
        "SELECT id, name, richtung, posten, steuerfall, satz, abzug_prozent, vorsteuer, aktiv FROM kategorie ORDER BY richtung DESC, id",
        r => new Kategorie(r.GetInt64(0), r.GetString(1), r.Aufzaehlung<Buchungsrichtung>(2), r.Aufzaehlung<EurPosten>(3), r.Aufzaehlung<Steuerfall>(4), r.Dezimal(5), r.GetInt32(6), r.Ja(7), r.Ja(8))));

    public long Speichern(Kategorie kategorie)
    {
        Pflicht(kategorie.Name, "Bitte gib einen Namen ein.");
        var einnahme = kategorie.Posten <= EurPosten.UmsatzsteuerErstattung;
        if (einnahme != (kategorie.Richtung == Buchungsrichtung.Einnahme)) throw new FachlicherFehler("Der EÜR-Posten passt nicht zur Richtung.");
        if (kategorie.AbzugProzent is < 0 or > 100) throw new FachlicherFehler("Der abziehbare Anteil liegt zwischen 0 und 100 Prozent.");
        // Alte Auswertungen dürfen sich nicht still ändern, sobald die Kategorie in festen Buchungen steckt.
        if (kategorie.Id != 0 && Kategorien().Single(k => k.Id == kategorie.Id) is var alt
            && (alt.Richtung, alt.Posten, alt.AbzugProzent, alt.Vorsteuer) != (kategorie.Richtung, kategorie.Posten, kategorie.AbzugProzent, kategorie.Vorsteuer)
            && datenbank.Lesen(a => a.Wert<long>("SELECT count(*) FROM position p JOIN buchung b ON b.id=p.buchung_id WHERE b.fest=1 AND p.kategorie_id=$id", ("$id", kategorie.Id))) > 0)
            throw new FachlicherFehler("Zu dieser Kategorie gibt es festgeschriebene Buchungen. Lege für eine andere steuerliche Behandlung eine neue Kategorie an.");
        return Ablegen("kategorie", kategorie.Id, kategorie,
            ("name", kategorie.Name.Trim()), ("richtung", kategorie.Richtung), ("posten", kategorie.Posten), ("steuerfall", kategorie.Steuerfall), ("satz", kategorie.Satz),
            ("abzug_prozent", kategorie.AbzugProzent), ("vorsteuer", kategorie.Vorsteuer), ("aktiv", kategorie.Aktiv));
    }

    public IReadOnlyList<Geschaeftsbereich> Bereiche() => datenbank.Lesen(a => a.Liste("SELECT id, name, aktiv FROM bereich ORDER BY name COLLATE NOCASE", r => new Geschaeftsbereich(r.GetInt64(0), r.GetString(1), r.Ja(2))));

    public long Speichern(Geschaeftsbereich bereich)
    {
        Pflicht(bereich.Name, "Bitte gib einen Namen ein.");
        return Ablegen("bereich", bereich.Id, bereich, ("name", bereich.Name.Trim()), ("aktiv", bereich.Aktiv));
    }

    public IReadOnlyList<Geldkonto> Geldkonten() => datenbank.Lesen(a => a.Liste("SELECT id, name, art, iban, anfang_cent, anfang_am, aktiv FROM geldkonto ORDER BY id",
        r => new Geldkonto(r.GetInt64(0), r.GetString(1), r.Aufzaehlung<Geldkontoart>(2), r.GetString(3), r.Betrag(4), r.Tag(5), r.Ja(6))));

    public long Speichern(Geldkonto konto)
    {
        Pflicht(konto.Name, "Bitte gib einen Namen ein.");
        IbanPruefen(konto.Iban);
        return Ablegen("geldkonto", konto.Id, konto, ("name", konto.Name.Trim()), ("art", konto.Art), ("iban", Pruefziffern.OhneLeerzeichen(konto.Iban)),
            ("anfang_cent", konto.Anfangsbestand.Cent), ("anfang_am", konto.AnfangAm), ("aktiv", konto.Aktiv));
    }

    public IReadOnlyList<Kontostand> Kontostaende(DateOnly? bis = null)
    {
        var bewegung = datenbank.Lesen(a => a.Liste("""
            SELECT konto, sum(cent) FROM (
                SELECT b.geldkonto_id konto, CASE WHEN b.art IN ('Einnahme','Privateinlage') THEN p.betrag_cent ELSE -p.betrag_cent END cent, b.datum FROM buchung b JOIN position p ON p.buchung_id=b.id WHERE b.geldkonto_id IS NOT NULL
                UNION ALL
                SELECT b.gegenkonto_id, p.betrag_cent, b.datum FROM buchung b JOIN position p ON p.buchung_id=b.id WHERE b.gegenkonto_id IS NOT NULL)
            WHERE $bis IS NULL OR datum <= $bis GROUP BY konto
            """, r => (Konto: r.GetInt64(0), Summe: r.Betrag(1)), ("$bis", bis))).ToDictionary(x => x.Konto, x => x.Summe);
        return [.. Geldkonten().Select(k => new Kontostand(k, k.Anfangsbestand + bewegung.GetValueOrDefault(k.Id)))];
    }

    public bool Entfernen(Kontakt kontakt) => Entfernen("kontakt", kontakt.Id);
    public bool Entfernen(Kategorie kategorie) => Entfernen("kategorie", kategorie.Id);
    public bool Entfernen(Geschaeftsbereich bereich) => Entfernen("bereich", bereich.Id);
    public bool Entfernen(Geldkonto konto) => Entfernen("geldkonto", konto.Id);

    // Tabellen- und Spaltennamen kommen nur aus dem Code oben, nie vom Benutzer.
    private long Ablegen<T>(string tabelle, long id, T inhalt, params (string Spalte, object? Wert)[] spalten) => datenbank.Schreiben(a =>
    {
        (string, object?)[] werte = [.. spalten.Select(s => ("$" + s.Spalte, s.Wert)), ("$id", id)];
        var neu = id == 0;
        if (neu) id = a.Einfuegen($"INSERT INTO {tabelle}({string.Join(',', spalten.Select(s => s.Spalte))}) VALUES({string.Join(',', spalten.Select(s => "$" + s.Spalte))})", werte[..^1]);
        else if (a.Ausfuehren($"UPDATE {tabelle} SET {string.Join(',', spalten.Select(s => $"{s.Spalte}=${s.Spalte}"))} WHERE id=$id", werte) == 0) throw new FachlicherFehler("Der Eintrag ist nicht mehr vorhanden.");
        a.Protokollieren(neu ? "angelegt" : "geändert", tabelle, id, Werte.AlsJson(inhalt));
        return id;
    });

    private bool Entfernen(string tabelle, long id) => datenbank.Schreiben(a =>
    {
        // Wiederholungen speichern ihre Vorlage als Text, dort greift kein Fremdschlüssel.
        var geloescht = !a.Liste("SELECT vorlage FROM wiederholung", r => Werte.AusJson<Domain.Buchen.Buchung>(r.GetString(0))).Any(v => tabelle switch
        {
            "kontakt" => v.KontaktId == id,
            "geldkonto" => v.GeldkontoId == id || v.GegenkontoId == id,
            "kategorie" => v.Positionen.Any(p => p.KategorieId == id),
            _ => v.Positionen.Any(p => p.BereichId == id),
        });
        if (geloescht)
            try { a.Ausfuehren($"DELETE FROM {tabelle} WHERE id=$id", ("$id", id)); }
            catch (Microsoft.Data.Sqlite.SqliteException e) when (e.SqliteExtendedErrorCode == 787) { geloescht = false; }
        if (!geloescht) a.Ausfuehren($"UPDATE {tabelle} SET aktiv=0 WHERE id=$id", ("$id", id));
        a.Protokollieren(geloescht ? "gelöscht" : "stillgelegt", tabelle, id, "");
        return geloescht;
    });

    private static void Pflicht(string text, string meldung) { if (string.IsNullOrWhiteSpace(text)) throw new FachlicherFehler(meldung); }

    private static void IbanPruefen(string iban) { if (!string.IsNullOrWhiteSpace(iban) && !Pruefziffern.IbanGueltig(iban)) throw new FachlicherFehler("Die IBAN enthält einen Tippfehler."); }

    private static void UstIdPruefen(string ustId) { if (!string.IsNullOrWhiteSpace(ustId) && !Pruefziffern.UstIdGueltig(ustId)) throw new FachlicherFehler("Die USt-IdNr. enthält einen Tippfehler."); }
}
