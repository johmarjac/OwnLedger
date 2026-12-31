using OwnLedger.Application;
using OwnLedger.Application.Rechnungen;
using OwnLedger.Application.Stammdaten;
using OwnLedger.Application.Tresor;
using OwnLedger.Domain.Rechnungen;
using OwnLedger.Infrastructure.Daten;

namespace OwnLedger.Infrastructure.Rechnungen;

public sealed class Angebotsverwaltung(Datenbank datenbank, IStammdaten stammdaten, IBelegspeicher speicher, IGeraeteEinstellungen geraet, TimeProvider uhr) : IAngebote
{
    private const string Abfrage = "SELECT a.id, a.nummer, a.inhalt, a.fest, a.antwort, a.rechnung_id, a.kontakt_id, coalesce(k.name, '') FROM angebot a LEFT JOIN kontakt k ON k.id=a.kontakt_id";

    public IReadOnlyList<Angebotsstand> Alle() => datenbank.Lesen(a => a.Liste(Abfrage + " ORDER BY a.fest, a.datum DESC, a.id DESC", Stand));

    public Angebotsstand Lesen(long id) => datenbank.Lesen(a => Lesen(a, id));

    public long Speichern(Rechnung entwurf) => datenbank.Schreiben(a =>
    {
        if (!entwurf.IstAngebot) throw new FachlicherFehler("Ein Angebot braucht einen Tag, bis zu dem es gilt.");
        if (entwurf.Id != 0 && Lesen(a, entwurf.Id).Angebot.Fest) throw new FachlicherFehler("Dieses Angebot ist schon ausgestellt. Nutze es als Vorlage für ein neues.");
        return Ablegen(a, entwurf with { Fest = false, Nummer = null, Aussteller = null, Empfaenger = null }, null);
    });

    public void Loeschen(long id) => datenbank.Schreiben(a =>
    {
        var alt = Lesen(a, id).Angebot;
        if (alt.Fest) throw new FachlicherFehler("Ein ausgestelltes Angebot bleibt erhalten.");
        a.Ausfuehren("DELETE FROM angebot WHERE id=$id", ("$id", id));
        a.Protokollieren("gelöscht", "angebot", id, Werte.AlsJson(alt));
    });

    public void Ausstellen(long id)
    {
        var jetzt = uhr.GetLocalNow();
        Dokumentablage.Ablegen(datenbank, speicher, jetzt, a =>
        {
            var r = Lesen(a, id).Angebot;
            if (r.Fest) throw new FachlicherFehler("Dieses Angebot ist schon ausgestellt.");
            r = r with { Aussteller = stammdaten.Unternehmen(), Empfaenger = stammdaten.Kontakte().FirstOrDefault(k => k.Id == r.KundeId) };
            if (r.Pruefen(r.Aussteller, r.Empfaenger) is { Count: > 0 } fehler) throw new FachlicherFehler(string.Join("\n", fehler));
            // Auch hier trennt das Gerätekürzel die Nummern, damit zwei Geräte nie dieselbe vergeben.
            var kuerzel = Rechnungsverwaltung.Anmelden(a, geraet);
            var anfang = $"AN-{r.Datum.Year}-{(kuerzel.Length > 0 ? kuerzel + "-" : "")}";
            var letzte = a.Wert<long?>("SELECT max(CAST(substr(nummer, length($p)+1) AS INTEGER)) FROM angebot WHERE substr(nummer, 1, length($p))=$p", ("$p", anfang)) ?? 0;
            r = r with { Fest = true, Nummer = $"{anfang}{letzte + 1:0000}" };
            return (Rechnungsdruck.Erzeugen(r, null, jetzt), $"Angebot {r.Nummer}", r.Datum, r.Empfaenger!.Name, beleg => Ablegen(a, r, beleg));
        });
    }

    public byte[] Dokument(long id) => Dokumentablage.Lesen(datenbank, speicher, "angebot", id);

    public void Beantworten(long id, Angebotsstatus? antwort) => datenbank.Schreiben(a =>
    {
        if (antwort is not (null or Angebotsstatus.Angenommen or Angebotsstatus.Abgelehnt)) throw new FachlicherFehler("Ein Angebot wird angenommen oder abgelehnt.");
        var stand = Lesen(a, id);
        if (!stand.Angebot.Fest) throw new FachlicherFehler("Stelle das Angebot zuerst aus.");
        if (stand.RechnungId is not null) throw new FachlicherFehler("Zu diesem Angebot gibt es schon eine Rechnung.");
        a.Ausfuehren("UPDATE angebot SET antwort=$s WHERE id=$id", ("$s", antwort?.ToString()), ("$id", id));
        a.Protokollieren("beantwortet", "angebot", id, antwort?.ToString() ?? "offen");
    });

    public long InRechnung(long id, DateOnly tag) => datenbank.Schreiben(a =>
    {
        var stand = Lesen(a, id);
        var r = stand.Angebot;
        if (!r.Fest) throw new FachlicherFehler("Stelle das Angebot zuerst aus.");
        if (stand.RechnungId is not null) throw new FachlicherFehler("Zu diesem Angebot gibt es schon eine Rechnung.");
        var rechnung = Rechnungsverwaltung.Ablegen(a, r with
        {
            Id = 0, Datum = tag, LeistungVon = tag, LeistungBis = null, GueltigBis = null, Nummer = null, Fest = false, Aussteller = null, Empfaenger = null,
            Einleitung = $"Rechnung zum Angebot {r.Nummer} vom {r.Datum:dd.MM.yyyy}.",
        });
        a.Ausfuehren("UPDATE angebot SET antwort='Angenommen', rechnung_id=$r WHERE id=$id", ("$r", rechnung), ("$id", id));
        a.Protokollieren("in Rechnung gestellt", "angebot", id, Werte.AlsJson(new { rechnung }));
        return rechnung;
    });

    private static long Ablegen(Arbeit a, Rechnung r, Guid? beleg)
    {
        (string, object?)[] werte = [("$n", r.Nummer), ("$d", r.Datum), ("$k", r.KundeId), ("$i", Werte.AlsJson(r)), ("$f", r.Fest), ("$b", beleg)];
        var id = r.Id;
        if (id == 0) id = a.Einfuegen("INSERT INTO angebot(nummer, datum, kontakt_id, inhalt, fest, beleg_id) VALUES($n,$d,$k,$i,$f,$b)", werte);
        else a.Ausfuehren("UPDATE angebot SET nummer=$n, datum=$d, kontakt_id=$k, inhalt=$i, fest=$f, beleg_id=$b WHERE id=$id", [.. werte, ("$id", id)]);
        a.Protokollieren(r.Fest ? "ausgestellt" : r.Id == 0 ? "angelegt" : "geändert", "angebot", id, Werte.AlsJson(r with { Id = id }));
        return id;
    }

    private static Angebotsstand Lesen(Arbeit a, long id) => a.Liste(Abfrage + " WHERE a.id=$id", Stand, ("$id", id)).FirstOrDefault() ?? throw new FachlicherFehler("Dieses Angebot gibt es nicht mehr.");

    private static Angebotsstand Stand(Microsoft.Data.Sqlite.SqliteDataReader r)
    {
        var angebot = Werte.AusJson<Rechnung>(r.GetString(2)) with { Id = r.GetInt64(0), Nummer = r.IsDBNull(1) ? null : r.GetString(1), Fest = r.Ja(3), KundeId = r.ZahlOderNull(6) };
        return new(angebot, angebot.Empfaenger?.Name ?? r.GetString(7), r.IsDBNull(4) ? null : Enum.Parse<Angebotsstatus>(r.GetString(4)), r.ZahlOderNull(5));
    }
}
