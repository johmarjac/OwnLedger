using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using OwnLedger.Application;
using OwnLedger.Application.Bank;
using OwnLedger.Application.Buchen;
using OwnLedger.Application.Rechnungen;
using OwnLedger.Domain;
using OwnLedger.Domain.Buchen;
using OwnLedger.Domain.Steuern;
using OwnLedger.Infrastructure.Daten;

namespace OwnLedger.Infrastructure.Bank;

public sealed class Bankimport(Datenbank datenbank, IBuchungen buchungen, IRechnungen rechnungen) : IBankimport
{
    /// <summary>So viele Tage dürfen eine erfasste Buchung und der Kontoumsatz auseinanderliegen.</summary>
    private const int Spielraum = 5;

    public CsvTabelle Lesen(byte[] datei) => Kontoauszug.Lesen(datei);

    public Spaltenzuordnung Zuordnung(CsvTabelle t) =>
        datenbank.Lesen(a => a.Einstellung(Merkschluessel(t))) is { } json ? Werte.AusJson<Spaltenzuordnung>(json) : Kontoauszug.Raten(t.Spalten);

    public IReadOnlyList<Kontoumsatz> Umwandeln(CsvTabelle t, Spaltenzuordnung z) => Kontoauszug.Umwandeln(t, z);

    public int Uebersprungen(CsvTabelle t, Spaltenzuordnung z) => t.Zeilen.Count(r => !Kontoauszug.Zaehlt(r, z));

    public Einleseergebnis Einlesen(long konto, CsvTabelle t, Spaltenzuordnung z)
    {
        var umsaetze = Kontoauszug.Umwandeln(t, z);
        if (umsaetze.Count == 0) throw new FachlicherFehler("Mit dieser Zuordnung enthält die Datei keine Umsätze.");
        return datenbank.Schreiben(a =>
        {
            var anfang = a.Liste("SELECT anfang_am FROM geldkonto WHERE id=$k", r => r.Tag(0), ("$k", konto)).Single();
            int neu = 0, bekannt = 0, frueher = 0;
            // Derselbe Umsatz heißt in PDF und Excel etwas anders. Gleicher Tag, Betrag und Name gilt als derselbe, wenn ihn diese Datei nicht schon wortgleich enthält.
            var wortgleich = umsaetze.ToHashSet();
            var andere = a.Liste("SELECT tag, betrag_cent, partner, iban, zweck FROM bankumsatz WHERE geldkonto_id=$k", r => new Kontoumsatz(r.Tag(0), r.Betrag(1), r.GetString(2), r.GetString(3), r.GetString(4)), ("$k", konto))
                .Where(u => !wortgleich.Contains(u)).GroupBy(Kern).ToDictionary(g => g.Key, g => g.Count());
            // Gleiche Umsätze eines Tages werden durchgezählt. So bleiben zwei echte gleiche Zahlungen zwei, dieselbe Zeile aus zwei Dateien aber eine.
            foreach (var gruppe in umsaetze.GroupBy(u => u))
            {
                var u = gruppe.Key;
                for (var nr = 1; nr <= gruppe.Count(); nr++)
                {
                    if (u.Tag < anfang) frueher++;
                    else if (andere.GetValueOrDefault(Kern(u)) is > 0 and var uebrig) { andere[Kern(u)] = uebrig - 1; bekannt++; }
                    else if (a.Ausfuehren("INSERT INTO bankumsatz(geldkonto_id, tag, betrag_cent, partner, iban, zweck, laufend) VALUES($k,$t,$b,$p,$i,$z,$n) ON CONFLICT DO NOTHING",
                        ("$k", konto), ("$t", u.Tag), ("$b", u.Betrag.Cent), ("$p", u.Partner), ("$i", u.Iban), ("$z", u.Zweck), ("$n", nr)) > 0) neu++;
                    else bekannt++;
                }
            }
            a.Einstellen(Merkschluessel(t), Werte.AlsJson(z));
            a.Protokollieren("eingelesen", "kontoumsätze", konto, $"{neu} neu, {bekannt} bekannt, {frueher} vor dem Anfangsbestand");
            return new Einleseergebnis(neu, bekannt, frueher);
        });
    }

    private static (DateOnly, Geldbetrag, string) Kern(Kontoumsatz u) => (u.Tag, u.Betrag, (u.Partner.Length > 0 ? u.Partner : u.Zweck).ToUpperInvariant());

    public IReadOnlyList<Bankumsatz> Offene()
    {
        // Eine stornierte Buchung zählt nicht, dann ist der Umsatz wieder offen.
        var offen = datenbank.Lesen(a => a.Liste("""
            SELECT id, geldkonto_id, tag, betrag_cent, partner, iban, zweck FROM bankumsatz u
            WHERE ignoriert=0 AND (buchung_id IS NULL OR EXISTS(SELECT 1 FROM buchung s WHERE s.storno_von=u.buchung_id)) ORDER BY tag, id
            """, r => new Bankumsatz(r.GetInt64(0), r.GetInt64(1), new(r.Tag(2), r.Betrag(3), r.GetString(4), r.GetString(5), r.GetString(6)), null)));
        if (offen.Count == 0) return offen;

        var verbunden = datenbank.Lesen(a => a.Liste("SELECT buchung_id, geldkonto_id, partner, iban FROM bankumsatz WHERE buchung_id IS NOT NULL", r => (Buchung: r.GetInt64(0), Konto: r.GetInt64(1), Partner: r.GetString(2), Iban: r.GetString(3))));
        var vergeben = verbunden.Select(v => (v.Buchung, v.Konto)).ToHashSet();
        var alle = buchungen.Alle().Where(b => b is { StornoVon: null, StorniertDurch: null }).ToList();
        var nachId = alle.ToDictionary(b => b.Id);
        var forderungen = rechnungen.Alle().Where(r => r.Offen.Cent != 0).ToList();
        var kontakte = datenbank.Lesen(a => a.Liste("SELECT id, name FROM kontakt", r => (Id: r.GetInt64(0), Name: r.GetString(1)))).ToDictionary(k => k.Id, k => k.Name);

        Bankvorschlag? vorschlag(Bankumsatz u)
        {
            var (tag, betrag, partner, iban, zweck) = u.Umsatz;
            bool verwandt(string name) => Aehnlich(name, partner) || Aehnlich(name, zweck);

            var vorhanden = alle.Where(b => b.Datum is { } d && b.Wirkung(u.GeldkontoId) == betrag && Math.Abs(d.DayNumber - tag.DayNumber) <= Spielraum && !vergeben.Contains((b.Id, u.GeldkontoId)))
                .MinBy(b => Math.Abs(b.Datum!.Value.DayNumber - tag.DayNumber));
            if (vorhanden is not null) return new(Vorschlagsart.Vorhanden, $"Schon gebucht: {vorhanden.Text}", BuchungId: vorhanden.Id);

            var rechnung = forderungen.FirstOrDefault(r => Math.Sign(r.Offen.Cent) == Math.Sign(betrag.Cent) && Math.Abs(betrag.Cent) <= Math.Abs(r.Offen.Cent) && EnthaeltNummer(zweck, r.Rechnung.Nummer!))
                ?? Einziger(forderungen.Where(r => r.Offen == betrag && r.Rechnung.Datum <= tag && verwandt(r.Kunde)));
            if (rechnung is not null) return new(Vorschlagsart.Rechnung, $"{(betrag.Cent < 0 ? "Rückzahlung" : betrag == rechnung.Offen ? "Zahlung" : "Teilzahlung")} für Rechnung {rechnung.Rechnung.Nummer}, {rechnung.Kunde}", RechnungId: rechnung.Rechnung.Id);

            var ausgabe = Einziger(alle.Where(b => b is { Art: Buchungsart.Ausgabe, Datum: null } && -b.Betrag.Cent == betrag.Cent
                && ((b.Belegnummer.Length > 0 && EnthaeltNummer(zweck, b.Belegnummer)) || (b.KontaktId is { } k && verwandt(kontakte[k])))));
            if (ausgabe is not null) return new(Vorschlagsart.OffeneAusgabe, $"Bezahlt: {ausgabe.Text}", BuchungId: ausgabe.Id);

            // Gleicher Partner wie früher: dieselbe Kategorie noch einmal, aber nur bei einer einzelnen Position.
            var muster = verbunden.Where(v => iban.Length > 0 ? v.Iban == iban : partner.Length > 0 && v.Partner == partner).Select(v => nachId.GetValueOrDefault(v.Buchung))
                .Where(b => b is { RechnungId: null, Positionen.Count: 1 } && Math.Sign(b.Wirkung(b.GeldkontoId ?? 0).Cent) == Math.Sign(betrag.Cent)).MaxBy(b => b!.Datum);
            return muster is null ? null : new(Vorschlagsart.WieZuletzt, $"Wie zuletzt: {muster.Text}", Vorlage: NachMuster(muster, u));
        }

        // Zwei gleiche Umsätze sollen nicht beide dieselbe Buchung oder Rechnung vorgeschlagen bekommen.
        var liste = new List<Bankumsatz>();
        foreach (var u in offen)
        {
            var v = vorschlag(u);
            if (v?.BuchungId is { } b) { vergeben.Add((b, u.GeldkontoId)); if (v.Art == Vorschlagsart.OffeneAusgabe) alle.RemoveAll(x => x.Id == b); }
            if (v?.RechnungId is { } r) forderungen.RemoveAll(x => x.Rechnung.Id == r);
            liste.Add(u with { Vorschlag = v });
        }
        return liste;
    }

    public long Uebernehmen(Bankumsatz u)
    {
        var v = u.Vorschlag ?? throw new FachlicherFehler("Für diesen Umsatz gibt es keinen Vorschlag.");
        if (v.RechnungId is { } rechnung) return AlsZahlung(u, rechnung);
        if (v.Art == Vorschlagsart.OffeneAusgabe) buchungen.Bezahlen(v.BuchungId!.Value, u.Umsatz.Tag, u.GeldkontoId);
        var id = v.BuchungId ?? buchungen.Speichern(v.Vorlage!);
        Zuordnen(u.Id, id);
        return id;
    }

    public long AlsZahlung(Bankumsatz u, long rechnungId)
    {
        var id = rechnungen.Zahlung(rechnungId, u.Umsatz.Tag, u.Umsatz.Betrag, u.GeldkontoId);
        Zuordnen(u.Id, id);
        return id;
    }

    public void Zuordnen(long umsatzId, long buchungId) => datenbank.Schreiben(a =>
    {
        a.Ausfuehren("UPDATE bankumsatz SET buchung_id=$b, ignoriert=0 WHERE id=$id", ("$b", buchungId), ("$id", umsatzId));
        a.Protokollieren("zugeordnet", "kontoumsatz", umsatzId, buchungId.ToString(CultureInfo.InvariantCulture));
    });

    public void Ignorieren(long umsatzId) => datenbank.Schreiben(a =>
    {
        a.Ausfuehren("UPDATE bankumsatz SET ignoriert=1 WHERE id=$id", ("$id", umsatzId));
        a.Protokollieren("ausgeblendet", "kontoumsatz", umsatzId, "");
    });

    public int IgnorierteZurueckholen() => datenbank.Schreiben(a =>
    {
        var anzahl = a.Ausfuehren("UPDATE bankumsatz SET ignoriert=0 WHERE ignoriert=1");
        if (anzahl > 0) a.Protokollieren("zurückgeholt", "kontoumsatz", "", anzahl.ToString(CultureInfo.InvariantCulture));
        return anzahl;
    });

    private static Buchung NachMuster(Buchung muster, Bankumsatz u)
    {
        var p = muster.Positionen[0];
        var betrag = new Geldbetrag(Math.Abs(u.Umsatz.Betrag.Cent));
        var neu = muster with
        {
            Id = 0, Datum = u.Umsatz.Tag, Belegdatum = null, Leistungsdatum = null, Belegnummer = "", EurJahr = null, Fest = false,
            Positionen = [p with { Betrag = betrag, Steuer = Steuerrechnung.Fuer(p.Steuerfall, betrag, p.Satz) }],
        };
        // Eine Umbuchung vom anderen Konto aus gesehen: Quelle und Ziel bleiben, wie sie waren.
        return muster.Art == Buchungsart.Umbuchung ? neu : neu with { GeldkontoId = u.GeldkontoId };
    }

    private static T? Einziger<T>(IEnumerable<T> treffer) where T : class => treffer.Take(2).ToList() is [var einer] ? einer : null;

    /// <summary>Die Nummer muss als Ganzes vorkommen, damit „2026-1“ nicht zu „2026-12“ passt. Leerzeichen im Verwendungszweck stören nicht.</summary>
    internal static bool EnthaeltNummer(string zweck, string nummer)
    {
        var (z, n) = (Kern(zweck), Kern(nummer));
        if (n.Length < 4) return false;
        for (var i = z.IndexOf(n, StringComparison.Ordinal); i >= 0; i = z.IndexOf(n, i + 1, StringComparison.Ordinal))
            if ((i + n.Length == z.Length || !char.IsDigit(z[i + n.Length])) && (i == 0 || !char.IsDigit(z[i - 1]) || !char.IsDigit(n[0]))) return true;
        return false;
        static string Kern(string t) => new([.. t.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant)]);
    }

    /// <summary>Mindestens die Hälfte der Namensteile kommt vor, Rechtsformen zählen nicht.</summary>
    internal static bool Aehnlich(string name, string text)
    {
        string[] ohne = ["GMBH", "UG", "AG", "KG", "OHG", "GBR", "EK", "MBH", "CO", "UND", "SE", "EV"];
        static string[] woerter(string t) => new string([.. t.Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue").Replace("Ä", "AE").Replace("Ö", "OE").Replace("Ü", "UE").Replace("ß", "ss").Select(c => char.IsLetterOrDigit(c) ? char.ToUpperInvariant(c) : ' ')]).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var teile = woerter(name).Where(w => w.Length > 1 && !ohne.Contains(w)).ToList();
        var vorhanden = woerter(text).ToHashSet();
        return teile.Count > 0 && teile.Count(vorhanden.Contains) * 2 >= teile.Count && teile.Any(w => w.Length > 2 && vorhanden.Contains(w));
    }

    private static string Merkschluessel(CsvTabelle t) => "csv." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', t.Spalten))))[..16];
}
