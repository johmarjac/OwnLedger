using OwnLedger.Application;
using OwnLedger.Application.Buchen;
using OwnLedger.Application.Stammdaten;
using OwnLedger.Domain;
using OwnLedger.Domain.Buchen;
using OwnLedger.Domain.Steuern;
using OwnLedger.Presentation.Grundlage;

namespace OwnLedger.Presentation.Buchen;

/// <summary>Was die Buchungsseiten gemeinsam brauchen, und der Weg zu einem neuen Formular.</summary>
public sealed record Buchungsdienste(IBuchungen Buchungen, IStammdaten Stammdaten, IBelege Belege, IGeraet Geraet, IFensterdienst Fenster, IDialoge Dialoge, TimeProvider Uhr)
{
    public DateOnly Heute => DateOnly.FromDateTime(Uhr.GetLocalNow().Date);

    public bool IstKleinunternehmer(DateOnly tag) => Steuerstatus.Am(Stammdaten.Steuerstatus(), tag)?.Besteuerung == Besteuerung.Kleinunternehmer;

    public BuchungBearbeiten Neu(Buchungsart art, params Beleg[] belege)
    {
        var leer = art is Buchungsart.Einnahme or Buchungsart.Ausgabe
            ? new Position(null, null, default, Steuerfall.Steuerpflichtig, 19, default)
            : new Position(null, null, default, Steuerfall.Ohne, 0, default);
        var tag = belege.Select(b => b.Datum).FirstOrDefault(d => d is not null) ?? Heute;
        return new(this, new Buchung(0, art, tag, "", [leer], Stammdaten.Geldkonten().FirstOrDefault(k => k.Aktiv)?.Id), belege);
    }

    public BuchungBearbeiten Oeffnen(long id) => new(this, Buchungen.Lesen(id), Belege.ZuBuchung(id));
}
