using OwnLedger.Domain;
using OwnLedger.Domain.Rechnungen;
using OwnLedger.Domain.Stammdaten;

namespace OwnLedger.Infrastructure.Rechnungen;

/// <summary>Zeichnet Zahlungserinnerungen und Mahnungen.</summary>
internal sealed class Mahnungsdruck : Briefbogen
{
    private readonly Mahnung _m;
    private readonly Rechnung _r;

    private Mahnungsdruck(Mahnung mahnung, Rechnung rechnung, Unternehmen aussteller) : base(aussteller) => (_m, _r) = (mahnung, rechnung);

    public static byte[] Erzeugen(Mahnung mahnung, Rechnung rechnung, Unternehmen aussteller, DateTimeOffset zeit) =>
        Erzeugen(() => new Mahnungsdruck(mahnung, rechnung, aussteller), $"{mahnung.Titel} zur Rechnung {rechnung.Nummer}", null, zeit);

    protected override void Zeichnen()
    {
        Briefkopf(_r.Empfaenger, [("Datum", Datum(_m.Datum)), ("Rechnungsnummer", _r.Nummer!), ("Rechnungsdatum", Datum(_r.Datum)), ("Fällig war am", Datum(_r.Faellig))], _m.Titel);
        Absatz("Guten Tag,");
        Absatz(_m.Text);
        _y += 8;
        Strich(Linie, Links, _y - 12);
        Zeile($"Rechnung {_r.Nummer} vom {Datum(_r.Datum)}", _r.Brutto);
        if (_m.Offen != _r.Brutto) Zeile("Bereits gezahlt oder erlassen", _m.Offen - _r.Brutto);
        if (_m.Gebuehr.Cent != 0) Zeile("Mahnkosten", _m.Gebuehr);
        if (_m.Zinsen.Cent != 0) Zeile("Verzugszinsen", _m.Zinsen);
        Strich(Linie, Links, _y - 6);
        _y += 8;
        Text("Zu zahlen", Summe, Schwarz, Links, _y);
        Rechtsbuendig(Euro(_m.Summe), Summe, Schwarz, Rechts, _y);
        _y += 28;
        Absatz(Zahlungsweg($"Bitte überweisen Sie {Euro(_m.Summe)} bis zum {Datum(_m.Frist)}", $"Zahlbar bis zum {Datum(_m.Frist)}.", _r.Nummer));
        Absatz("Mit freundlichen Grüßen");
        Absatz(Inhaber);
    }

    private void Zeile(string name, Geldbetrag betrag)
    {
        Text(name, Normal, Schwarz, Links, _y);
        Rechtsbuendig(Euro(betrag), Normal, Schwarz, Rechts, _y);
        _y += 15;
    }
}
