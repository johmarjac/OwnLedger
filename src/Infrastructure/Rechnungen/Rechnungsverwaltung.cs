using System.Globalization;
using System.Security.Cryptography;
using OwnLedger.Application;
using OwnLedger.Application.Buchen;
using OwnLedger.Application.Rechnungen;
using OwnLedger.Application.Stammdaten;
using OwnLedger.Application.Tresor;
using OwnLedger.Domain;
using OwnLedger.Domain.Buchen;
using OwnLedger.Domain.Rechnungen;
using OwnLedger.Domain.Stammdaten;
using OwnLedger.Domain.Steuern;
using OwnLedger.Infrastructure.Buchen;
using OwnLedger.Infrastructure.Daten;

namespace OwnLedger.Infrastructure.Rechnungen;

public sealed class Rechnungsverwaltung(Datenbank datenbank, IStammdaten stammdaten, IBelegspeicher speicher, IGeraeteEinstellungen geraet, TimeProvider uhr) : IRechnungen
{
    private const string Einstellungsschluessel = "rechnungen";
    private const string Buchschluessel = "buch.id";
    private const string Geraeteschluessel = "geraet.id";

    private const string Abfrage = """
        SELECT r.id, r.nummer, r.datum, r.inhalt, r.fest, r.storno_von, r.beleg_id, r.ausgebucht_cent, r.ausgebucht_am, s.id, coalesce(k.name, ''), r.kontakt_id,
               coalesce((SELECT sum(p.betrag_cent) FROM buchung b JOIN position p ON p.buchung_id=b.id WHERE b.rechnung_id=r.id), 0)
        FROM rechnung r LEFT JOIN rechnung s ON s.storno_von=r.id AND s.fest=1 LEFT JOIN kontakt k ON k.id=r.kontakt_id
        """;

    public Rechnungseinstellungen Einstellungen() =>
        datenbank.Lesen(a => Einstellung(a, Einstellungsschluessel)) is { } json ? Werte.AusJson<Rechnungseinstellungen>(json) : new();

    public void Speichern(Rechnungseinstellungen e)
    {
        if (e.Zahlungsziel is < 0 or > 365) throw new FachlicherFehler("Das Zahlungsziel liegt zwischen 0 und 365 Tagen.");
        if (e.Praefix.Length > 20) throw new FachlicherFehler("Der Text vor der Rechnungsnummer darf höchstens 20 Zeichen haben.");
        datenbank.Schreiben(a =>
        {
            Einstellen(a, Einstellungsschluessel, Werte.AlsJson(e));
            a.Protokollieren("geändert", "einstellung", Einstellungsschluessel, Werte.AlsJson(e));
        });
    }

    public void GeraetAnmelden()
    {
        // Weitere Geräte melden sich erst mit ihrer ersten Rechnung an. Sonst stünde nach dem Beitreten gleich ein Abgleich an, der auf einen Konflikt laufen kann.
        if (datenbank.Lesen(a => a.Wert<long>("SELECT count(*) FROM nummernkreis")) > 0) return;
        datenbank.Schreiben(a => Anmelden(a));
    }

    public int LetzteNummer(int jahr) => datenbank.Lesen(a => geraet.Lesen(Geraeteschluessel) is { } id && Kuerzel(a, id) is { } kuerzel ? LetzteNummer(a, kuerzel, jahr) : 0);

    public void LetzteNummerSetzen(int jahr, int nummer) => datenbank.Schreiben(a =>
    {
        var kuerzel = Anmelden(a);
        if (nummer < LetzteNummer(a, kuerzel, jahr)) throw new FachlicherFehler("Der Zähler lässt sich nur erhöhen, sonst gäbe es Nummern doppelt.");
        if (nummer > 999_999) throw new FachlicherFehler("Die Nummer ist zu groß.");
        Merken(a, kuerzel, jahr, nummer);
        a.Protokollieren("gesetzt", "nummernstand", $"{kuerzel}/{jahr}", nummer.ToString(CultureInfo.InvariantCulture));
    });

    public IReadOnlyList<Rechnungsstand> Alle() => datenbank.Lesen(a => a.Liste(Abfrage + " ORDER BY r.fest, r.datum DESC, r.id DESC", Stand));

    public Rechnungsstand Lesen(long id) => datenbank.Lesen(a => Lesen(a, id));

    public long Speichern(Rechnung entwurf) => datenbank.Schreiben(a =>
    {
        if (entwurf.Id != 0 && Lesen(a, entwurf.Id).Rechnung.Fest) throw new FachlicherFehler("Diese Rechnung ist festgeschrieben. Sie lässt sich nur noch stornieren.");
        return Ablegen(a, entwurf with { Fest = false, Nummer = null, Aussteller = null, Empfaenger = null, StornoVon = null, StornoNummer = null, StornoDatum = null });
    });

    public void Loeschen(long id) => datenbank.Schreiben(a =>
    {
        var alt = Lesen(a, id).Rechnung;
        if (alt.Fest) throw new FachlicherFehler("Diese Rechnung ist festgeschrieben. Sie lässt sich nur noch stornieren.");
        a.Ausfuehren("DELETE FROM rechnung WHERE id=$id", ("$id", id));
        a.Protokollieren("gelöscht", "rechnung", id, Werte.AlsJson(alt));
    });

    public byte[] Vorschau(Rechnung entwurf) => Rechnungsdruck.Erzeugen(MitAnschriften(entwurf) with { Nummer = null, Fest = false }, null, uhr.GetLocalNow());

    public void Festschreiben(long id) => Fertigstellen(a =>
    {
        var r = Lesen(a, id).Rechnung;
        if (r.Fest) throw new FachlicherFehler("Diese Rechnung ist schon festgeschrieben.");
        return r;
    });

    public long Stornieren(long id, DateOnly tag) => Fertigstellen(a =>
    {
        var alt = Lesen(a, id);
        if (!alt.Rechnung.Fest) throw new FachlicherFehler("Einen Entwurf kannst du einfach löschen.");
        if (alt.Rechnung.IstStorno) throw new FachlicherFehler("Eine Stornorechnung lässt sich nicht stornieren. Schreibe einfach eine neue Rechnung.");
        if (alt.StorniertDurch is not null) throw new FachlicherFehler("Diese Rechnung ist bereits storniert.");
        if (tag < alt.Rechnung.Datum) throw new FachlicherFehler("Das Storno darf nicht vor der Rechnung liegen.");
        return alt.Rechnung.Storno(tag);
    });

    public long Zahlung(long id, DateOnly tag, Geldbetrag betrag, long geldkontoId) => datenbank.Schreiben(a =>
    {
        var stand = Lesen(a, id);
        var r = stand.Rechnung;
        if (!r.Fest || r.IstStorno) throw new FachlicherFehler("Zahlungen gehören zu einer festgeschriebenen Rechnung.");
        if (betrag.Cent == 0) throw new FachlicherFehler("Bitte gib einen Betrag ein.");
        if (betrag.Cent > 0 && betrag.Cent > stand.Offen.Cent) throw new FachlicherFehler("Der Betrag ist höher als der offene Rest. Buche den Überschuss als eigene Einnahme oder zahle ihn zurück.");
        if (betrag.Cent < 0 && -betrag.Cent > stand.Bezahlt.Cent) throw new FachlicherFehler("Es lässt sich nicht mehr zurückzahlen, als eingegangen ist.");
        var bisher = a.Liste("SELECT p.kategorie_id, p.satz, sum(p.betrag_cent), sum(p.steuer_cent) FROM buchung b JOIN position p ON p.buchung_id=b.id WHERE b.rechnung_id=$id GROUP BY p.kategorie_id, p.satz",
            z => new Rechnungsanteil(z.ZahlOderNull(0), z.Dezimal(1), z.Betrag(2), z.Betrag(3)), ("$id", id));
        var buchung = Buchungsverwaltung.Ablegen(a, new Buchung(0, Buchungsart.Einnahme, tag, $"{(betrag.Cent < 0 ? "Rückzahlung" : "Zahlung")} Rechnung {r.Nummer}, {r.Empfaenger!.Name}",
            [.. r.Aufteilen(betrag, bisher).Select(t => new Position(t.KategorieId, r.BereichId, t.Brutto, r.Steuerfall, t.Satz, t.Steuer))],
            geldkontoId, KontaktId: r.KundeId, Belegdatum: r.Datum, Leistungsdatum: r.LeistungEnde, Belegnummer: r.Nummer!, RechnungId: id));
        a.Ausfuehren("INSERT INTO beleg_buchung VALUES($beleg,$b)", ("$beleg", stand.BelegId), ("$b", buchung));
        return buchung;
    });

    public IReadOnlyList<Buchung> Zahlungen(long id) => datenbank.Lesen(a =>
        a.Liste("SELECT id FROM buchung WHERE rechnung_id=$id ORDER BY datum, id", r => r.GetInt64(0), ("$id", id)).Select(b => Buchungsverwaltung.Lesen(a, b)).ToList());

    public void Ausbuchen(long id, DateOnly tag) => datenbank.Schreiben(a =>
    {
        var stand = Lesen(a, id);
        if (stand.Offen.Cent <= 0 || stand.StorniertDurch is not null) throw new FachlicherFehler("Bei dieser Rechnung ist nichts mehr offen.");
        if (tag < stand.Rechnung.Datum) throw new FachlicherFehler("Der Tag liegt vor der Rechnung.");
        var betrag = stand.Ausgebucht + stand.Offen;
        a.Ausfuehren("UPDATE rechnung SET ausgebucht_cent=$c, ausgebucht_am=$t WHERE id=$id", ("$c", betrag.Cent), ("$t", tag), ("$id", id));
        a.Protokollieren("ausgebucht", "rechnung", id, Werte.AlsJson(new { betrag = betrag.Cent, tag }));
    });

    public byte[] Dokument(long id)
    {
        var (beleg, summe) = datenbank.Lesen(a => a.Liste("SELECT b.id, b.pruefsumme FROM beleg b JOIN rechnung r ON r.beleg_id=b.id WHERE r.id=$id", r => (Guid.Parse(r.GetString(0)), r.GetString(1)), ("$id", id))).Single();
        return speicher.Lesen(beleg, summe);
    }

    public byte[] XRechnung(long id)
    {
        var r = Lesen(id).Rechnung;
        if (!r.Fest) throw new FachlicherFehler("Schreibe die Rechnung zuerst fest.");
        // Die Kontaktdaten dürfen nachgetragen werden, sie gehören nicht zu den Pflichtangaben der Rechnung.
        var (u, k) = (stammdaten.Unternehmen(), stammdaten.Kontakte().FirstOrDefault(k => k.Id == r.KundeId));
        static string sonst(string alt, string? neu) => alt.Length > 0 ? alt : neu ?? "";
        r = r with
        {
            Aussteller = r.Aussteller! with { Email = sonst(r.Aussteller.Email, u.Email), Telefon = sonst(r.Aussteller.Telefon, u.Telefon) },
            Empfaenger = r.Empfaenger! with { Email = sonst(r.Empfaenger.Email, k?.Email), Kaeuferreferenz = sonst(r.Empfaenger.Kaeuferreferenz, k?.Kaeuferreferenz) },
        };
        if (ERechnungSchreiber.FehltFuerXRechnung(r) is { Count: > 0 } fehlt) throw new FachlicherFehler("Für eine XRechnung fehlt noch:\n" + string.Join("\n", fehlt.Select(f => "• " + f)));
        return ERechnungSchreiber.Schreiben(r, ERechnungSchreiber.XRechnung);
    }

    /// <summary>Nummer, Dokument und Eintrag entstehen in einer Transaktion. Scheitert etwas, ist auch die Nummer nicht vergeben.</summary>
    private long Fertigstellen(Func<Arbeit, Rechnung> holen)
    {
        Guid? datei = null;
        (string Schluessel, int Nummer) merken = ("", 0);
        long id;
        try
        {
            id = datenbank.Schreiben(a =>
            {
                var r = holen(a);
                // Ein Storno übernimmt die Angaben der ursprünglichen Rechnung.
                if (!r.IstStorno) r = MitAnschriften(r);
                var fehler = r.IstStorno ? [] : r.Pruefen(r.Aussteller!, r.Empfaenger).ToList();
                if (!r.IstStorno && Steuerstatus.Am(stammdaten.Steuerstatus(), r.LeistungEnde) is { } status && status.Besteuerung == Besteuerung.Kleinunternehmer != (r.Steuerfall == Steuerfall.Kleinunternehmer))
                    fehler.Add(status.Besteuerung == Besteuerung.Kleinunternehmer ? "Als Kleinunternehmer darfst du hier keine andere Umsatzsteuer-Behandlung wählen." : "Zum Leistungsdatum bist du kein Kleinunternehmer.");
                if (fehler.Count > 0) throw new FachlicherFehler(string.Join("\n", fehler));

                var kuerzel = Anmelden(a);
                var laufend = LetzteNummer(a, kuerzel, r.Datum.Year) + 1;
                var praefix = Einstellung(a, Einstellungsschluessel) is { } json ? Werte.AusJson<Rechnungseinstellungen>(json).Praefix : "";
                r = r with { Fest = true, Nummer = $"{praefix}{r.Datum.Year}-{(kuerzel.Length > 0 ? kuerzel + "-" : "")}{laufend:0000}" };
                if (a.Wert<long>("SELECT count(*) FROM rechnung WHERE nummer=$n", ("$n", r.Nummer)) > 0) throw new FachlicherFehler($"Die Nummer {r.Nummer} gibt es schon. Bitte erhöhe den Zähler in den Rechnungseinstellungen.");

                var jetzt = uhr.GetLocalNow();
                var pdf = Rechnungsdruck.Erzeugen(r, ERechnungSchreiber.Schreiben(r, ERechnungSchreiber.En16931), jetzt);
                var ablage = speicher.Ablegen(pdf);
                datei = ablage.Id;
                Belegverwaltung.Eintragen(a, new Beleg(ablage.Id, $"{(r.IstStorno ? "Stornorechnung" : "Rechnung")} {r.Nummer}.pdf", "application/pdf", ablage.Groesse, ablage.Pruefsumme, jetzt, r.Datum, r.Empfaenger!.Name, []));
                merken = (Merken(a, kuerzel, r.Datum.Year, laufend), laufend);
                return Ablegen(a, r, ablage.Id);
            });
        }
        catch
        {
            if (datei is { } waise) speicher.Loeschen(waise);
            throw;
        }
        geraet.Schreiben(merken.Schluessel, merken.Nummer.ToString(CultureInfo.InvariantCulture));
        return id;
    }

    private Rechnung MitAnschriften(Rechnung r) => r with { Aussteller = stammdaten.Unternehmen(), Empfaenger = stammdaten.Kontakte().FirstOrDefault(k => k.Id == r.KundeId) };

    private static long Ablegen(Arbeit a, Rechnung r, Guid? beleg = null)
    {
        (string, object?)[] werte = [("$n", r.Nummer), ("$d", r.Datum), ("$k", r.KundeId), ("$i", Werte.AlsJson(r)), ("$f", r.Fest), ("$s", r.StornoVon), ("$b", beleg)];
        var id = r.Id;
        if (id == 0) id = a.Einfuegen("INSERT INTO rechnung(nummer, datum, kontakt_id, inhalt, fest, storno_von, beleg_id) VALUES($n,$d,$k,$i,$f,$s,$b)", werte);
        else a.Ausfuehren("UPDATE rechnung SET nummer=$n, datum=$d, kontakt_id=$k, inhalt=$i, fest=$f, storno_von=$s, beleg_id=$b WHERE id=$id", [.. werte, ("$id", id)]);
        a.Protokollieren(r.Fest ? r.IstStorno ? "storniert" : "festgeschrieben" : r.Id == 0 ? "angelegt" : "geändert", "rechnung", id, Werte.AlsJson(r with { Id = id }));
        return id;
    }

    private static Rechnungsstand Lesen(Arbeit a, long id) => a.Liste(Abfrage + " WHERE r.id=$id", Stand, ("$id", id)).FirstOrDefault() ?? throw new FachlicherFehler("Diese Rechnung gibt es nicht mehr.");

    private static Rechnungsstand Stand(Microsoft.Data.Sqlite.SqliteDataReader r)
    {
        var rechnung = Werte.AusJson<Rechnung>(r.GetString(3)) with { Id = r.GetInt64(0), Nummer = r.IsDBNull(1) ? null : r.GetString(1), Fest = r.Ja(4), StornoVon = r.ZahlOderNull(5), KundeId = r.ZahlOderNull(11) };
        return new(rechnung, rechnung.Empfaenger?.Name ?? r.GetString(10), r.Betrag(12), r.Betrag(7), r.TagOderNull(8), r.ZahlOderNull(9), r.IsDBNull(6) ? null : Guid.Parse(r.GetString(6)));
    }

    // Nummernkreise: Das erste Gerät eines Buchs zählt ohne Kürzel, jedes weitere bekommt eines.
    // So vergeben zwei Geräte auch ohne Verbindung nie dieselbe Nummer.
    private string Anmelden(Arbeit a)
    {
        var id = geraet.Lesen(Geraeteschluessel);
        if (id is null) geraet.Schreiben(Geraeteschluessel, id = Guid.NewGuid().ToString("N"));
        if (Kuerzel(a, id) is { } vorhanden) return vorhanden;
        if (Einstellung(a, Buchschluessel) is null) Einstellen(a, Buchschluessel, Guid.NewGuid().ToString("N"));
        var kuerzel = "";
        while (a.Wert<long>("SELECT count(*) FROM nummernkreis WHERE kuerzel=$k", ("$k", kuerzel)) > 0 || (kuerzel.Length == 0 && a.Wert<long>("SELECT count(*) FROM nummernkreis") > 0))
            kuerzel = RandomNumberGenerator.GetString("ABCDEFGHJKLMNPQRSTUVWXYZ", 3);
        a.Ausfuehren("INSERT INTO nummernkreis VALUES($g,$k)", ("$g", id), ("$k", kuerzel));
        a.Protokollieren("angelegt", "nummernkreis", id, kuerzel);
        return kuerzel;
    }

    private static string? Kuerzel(Arbeit a, string id) => a.Wert<string>("SELECT kuerzel FROM nummernkreis WHERE geraet=$g", ("$g", id));

    /// <summary>
    /// Der Zähler steht zusätzlich außerhalb des Buchs. Wird eine ältere Sicherung eingespielt, vergibt das Gerät deshalb keine schon benutzte Nummer noch einmal.
    /// </summary>
    private int LetzteNummer(Arbeit a, string kuerzel, int jahr) => Math.Max(
        (int)a.Wert<long>("SELECT letzte FROM nummernstand WHERE kuerzel=$k AND jahr=$j", ("$k", kuerzel), ("$j", jahr)),
        int.TryParse(geraet.Lesen(Merkschluessel(a, jahr)), out var gemerkt) ? gemerkt : 0);

    /// <summary>Liefert den Schlüssel, unter dem sich auch das Gerät den Stand merkt, sobald die Änderung gilt.</summary>
    private static string Merken(Arbeit a, string kuerzel, int jahr, int nummer)
    {
        a.Ausfuehren("INSERT INTO nummernstand VALUES($k,$j,$n) ON CONFLICT DO UPDATE SET letzte=$n", ("$k", kuerzel), ("$j", jahr), ("$n", nummer));
        return Merkschluessel(a, jahr);
    }

    private static string Merkschluessel(Arbeit a, int jahr) => $"zaehler.{Einstellung(a, Buchschluessel)}.{jahr}";

    private static string? Einstellung(Arbeit a, string schluessel) => a.Wert<string>("SELECT wert FROM einstellung WHERE schluessel=$s", ("$s", schluessel));
    private static void Einstellen(Arbeit a, string schluessel, string wert) => a.Ausfuehren("INSERT INTO einstellung VALUES($s,$w) ON CONFLICT DO UPDATE SET wert=$w", ("$s", schluessel), ("$w", wert));
}
