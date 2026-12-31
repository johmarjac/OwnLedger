using OwnLedger.Application;
using OwnLedger.Application.Rechnungen;
using OwnLedger.Application.Stammdaten;
using OwnLedger.Application.Tresor;
using OwnLedger.Domain.Rechnungen;
using OwnLedger.Infrastructure.Daten;

namespace OwnLedger.Infrastructure.Rechnungen;

public sealed class Mahnwesen(Datenbank datenbank, IStammdaten stammdaten, IBelegspeicher speicher, TimeProvider uhr) : IMahnungen
{
    public IReadOnlyList<Mahnung> Zu(long rechnungId) => datenbank.Lesen(a => Zu(a, rechnungId));

    public Mahnung Vorlage(long rechnungId, DateOnly tag) => datenbank.Lesen(a =>
    {
        var stand = Rechnungsverwaltung.Lesen(a, rechnungId);
        var stufe = Math.Min(Mahnung.HoechsteStufe, (Zu(a, rechnungId).LastOrDefault()?.Stufe ?? 0) + 1);
        return new Mahnung(0, rechnungId, stufe, tag, tag.AddDays(stufe == 1 ? 7 : 10), stand.Offen, default, default, Mahnung.Vorlagentext(stufe));
    });

    public byte[] Vorschau(Mahnung mahnung) => datenbank.Lesen(a => Pdf(a, mahnung, uhr.GetLocalNow()).Pdf);

    public long Erstellen(Mahnung mahnung)
    {
        var jetzt = uhr.GetLocalNow();
        return Dokumentablage.Ablegen(datenbank, speicher, jetzt, a =>
        {
            var (pdf, r) = Pdf(a, mahnung, jetzt);
            return (pdf, $"{mahnung.Titel} {r.Nummer} vom {mahnung.Datum:yyyy-MM-dd}", mahnung.Datum, r.Empfaenger!.Name, beleg =>
            {
                var id = a.Einfuegen("INSERT INTO mahnung(rechnung_id, stufe, datum, frist, offen_cent, gebuehr_cent, zinsen_cent, text, beleg_id) VALUES($r,$s,$d,$f,$o,$g,$z,$t,$b)",
                    ("$r", mahnung.RechnungId), ("$s", mahnung.Stufe), ("$d", mahnung.Datum), ("$f", mahnung.Frist), ("$o", mahnung.Offen.Cent), ("$g", mahnung.Gebuehr.Cent), ("$z", mahnung.Zinsen.Cent), ("$t", mahnung.Text), ("$b", beleg));
                a.Protokollieren("angelegt", "mahnung", id, Werte.AlsJson(mahnung with { Id = id }));
                return id;
            });
        });
    }

    public byte[] Dokument(long id) => Dokumentablage.Lesen(datenbank, speicher, "mahnung", id);

    private (byte[] Pdf, Rechnung Rechnung) Pdf(Arbeit a, Mahnung m, DateTimeOffset zeit)
    {
        var stand = Rechnungsverwaltung.Lesen(a, m.RechnungId);
        var r = stand.Rechnung;
        if (!r.Fest || r.IstStorno || stand.StorniertDurch is not null) throw new FachlicherFehler("Mahnen lässt sich nur eine gültige, ausgestellte Rechnung.");
        if (m.Offen != stand.Offen) throw new FachlicherFehler("Der offene Betrag hat sich inzwischen geändert. Bitte beginne die Mahnung neu.");
        if (m.Datum <= r.Faellig) throw new FachlicherFehler("Diese Rechnung ist noch nicht überfällig.");
        if (m.Pruefen() is { Count: > 0 } fehler) throw new FachlicherFehler(string.Join("\n", fehler));
        // Die eigene Bankverbindung kann seit der Rechnung gewechselt haben, deshalb gelten hier die aktuellen Stammdaten.
        return (Mahnungsdruck.Erzeugen(m, r, stammdaten.Unternehmen(), zeit), r);
    }

    private static IReadOnlyList<Mahnung> Zu(Arbeit a, long rechnungId) => a.Liste("SELECT id, rechnung_id, stufe, datum, frist, offen_cent, gebuehr_cent, zinsen_cent, text FROM mahnung WHERE rechnung_id=$r ORDER BY id",
        r => new Mahnung(r.GetInt64(0), r.GetInt64(1), r.GetInt32(2), r.TagOderNull(3)!.Value, r.TagOderNull(4)!.Value, r.Betrag(5), r.Betrag(6), r.Betrag(7), r.GetString(8)), ("$r", rechnungId));
}
