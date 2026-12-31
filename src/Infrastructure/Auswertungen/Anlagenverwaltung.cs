using OwnLedger.Application;
using OwnLedger.Application.Auswertungen;
using OwnLedger.Application.Buchen;
using OwnLedger.Application.Stammdaten;
using OwnLedger.Domain;
using OwnLedger.Domain.Buchen;
using OwnLedger.Domain.Steuern;
using OwnLedger.Infrastructure.Daten;

namespace OwnLedger.Infrastructure.Auswertungen;

public sealed class Anlagenverwaltung(Datenbank datenbank, IBuchungen buchungen, IStammdaten stammdaten) : IAnlagen
{
    public IReadOnlyList<Anlage> Alle() => datenbank.Lesen(a => a.Liste(
        "SELECT id, name, art, methode, angeschafft_am, kosten_cent, jahre, prozent, uebernommen_bis, abgeschrieben_cent, abgang_am, buchung_id, notiz FROM anlage ORDER BY angeschafft_am, id",
        r => new Anlage(r.GetInt64(0), r.GetString(1), r.Aufzaehlung<Anlagenart>(2), r.Aufzaehlung<Abschreibungsart>(3), r.Tag(4), r.Betrag(5), r.GetInt32(6), r.Dezimal(7),
            (int?)r.ZahlOderNull(8), r.Betrag(9), r.TagOderNull(10), r.ZahlOderNull(11), r.GetString(12))));

    public long Speichern(Anlage n)
    {
        if (n.Pruefen() is [var fehler, ..]) throw new FachlicherFehler(fehler);
        return datenbank.Schreiben(a =>
        {
            (string, object?)[] werte = [("$name", n.Name.Trim()), ("$art", n.Art), ("$methode", n.Methode), ("$am", n.AngeschafftAm), ("$kosten", n.Kosten.Cent), ("$jahre", n.Jahre), ("$prozent", n.Prozent),
                ("$bis", n.UebernommenBis), ("$weg", n.Abgeschrieben.Cent), ("$abgang", n.AbgangAm), ("$buchung", n.BuchungId), ("$notiz", n.Notiz), ("$id", n.Id)];
            var id = n.Id;
            if (id == 0) id = a.Einfuegen("INSERT INTO anlage(name, art, methode, angeschafft_am, kosten_cent, jahre, prozent, uebernommen_bis, abgeschrieben_cent, abgang_am, buchung_id, notiz) VALUES($name,$art,$methode,$am,$kosten,$jahre,$prozent,$bis,$weg,$abgang,$buchung,$notiz)", werte[..^1]);
            else if (a.Ausfuehren("UPDATE anlage SET name=$name, art=$art, methode=$methode, angeschafft_am=$am, kosten_cent=$kosten, jahre=$jahre, prozent=$prozent, uebernommen_bis=$bis, abgeschrieben_cent=$weg, abgang_am=$abgang, buchung_id=$buchung, notiz=$notiz WHERE id=$id", werte) == 0) throw new FachlicherFehler("Diese Anlage gibt es nicht mehr.");
            a.Protokollieren(n.Id == 0 ? "angelegt" : "geändert", "anlage", id, Werte.AlsJson(n with { Id = id }));
            return id;
        });
    }

    public void Loeschen(long id) => datenbank.Schreiben(a =>
    {
        if (a.Ausfuehren("DELETE FROM anlage WHERE id=$id", ("$id", id)) > 0) a.Protokollieren("gelöscht", "anlage", id, "");
    });

    public IReadOnlyList<Buchung> OhneAnlage()
    {
        var kauf = Kaufkategorien();
        var erfasst = Alle().Select(a => a.BuchungId).OfType<long>().ToHashSet();
        return [.. buchungen.Alle().Where(b => b is { Art: Buchungsart.Ausgabe, StornoVon: null, StorniertDurch: null } && !erfasst.Contains(b.Id) && b.Positionen.Any(p => kauf.Contains(p.KategorieId!.Value)))];
    }

    public Anlage Vorlage(Buchung b)
    {
        var kauf = Kaufkategorien();
        var kategorien = stammdaten.Kategorien().ToDictionary(k => k.Id);
        var status = stammdaten.Steuerstatus();
        var kosten = b.Positionen.Where(p => kauf.Contains(p.KategorieId!.Value))
            .Sum(p => (p.Betrag - (p.Steuerfall.SteuerZusaetzlich() ? default : Umsatzsteuer.AbziehbareVorsteuer(b, p, kategorien[p.KategorieId!.Value], status))).Cent);
        return new(0, b.Text, Anlagenart.Beweglich, Abschreibungsart.Linear, b.Leistungsdatum ?? b.Belegdatum ?? b.Datum!.Value, new(kosten), BuchungId: b.Id);
    }

    public IReadOnlyList<Anlagenzeile> Verzeichnis(int jahr) =>
        [.. Alle().Where(a => a.AngeschafftAm.Year <= jahr && !(a.AbgangAm?.Year < jahr)).Select(a =>
        {
            var neu = a.AngeschafftAm.Year == jahr;
            var anfang = neu ? Geldbetrag.Null : a.Buchwert(jahr - 1);
            var p = a.Plan(jahr).FirstOrDefault(p => p.Jahr == jahr);
            return new Anlagenzeile(a, anfang, neu ? a.Kosten : Geldbetrag.Null, p?.Abschreibung ?? default, p?.Restbuchwert ?? default, a.Buchwert(jahr));
        })];

    public byte[] AlsCsv(int jahr) => Vollexport.AnlagenCsv(Verzeichnis(jahr));

    private HashSet<long> Kaufkategorien() => [.. stammdaten.Kategorien().Where(k => k.Posten == EurPosten.Anlagekauf).Select(k => k.Id)];
}
