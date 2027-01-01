using OwnLedger.Application;
using OwnLedger.Application.Buchen;
using OwnLedger.Application.Rechnungen;
using OwnLedger.Application.Stammdaten;
using OwnLedger.Domain;
using OwnLedger.Domain.Buchen;
using OwnLedger.Domain.Stammdaten;
using OwnLedger.Domain.Steuern;
using OwnLedger.Presentation.Grundlage;

namespace OwnLedger.Presentation.Buchen;

/// <summary>Was die Buchungsseiten gemeinsam brauchen, und der Weg zu einem neuen Formular.</summary>
public sealed record Buchungsdienste(IBuchungen Buchungen, IStammdaten Stammdaten, IBelege Belege, IGeraet Geraet, IFensterdienst Fenster, IDialoge Dialoge, TimeProvider Uhr, IERechnungsleser Leser, IBelegtexte Texte)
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

    /// <summary>Liest Betrag, Datum und Lieferant aus einem Beleg. Scheitert nie, dann fehlen die Angaben eben.</summary>
    public async Task<Belegangaben> Erkennen(Beleg beleg)
    {
        try
        {
            var text = await Texte.Zeilen(beleg);
            if (text.Length == 0) return Belegangaben.Keine;
            var (u, namen) = (Stammdaten.Unternehmen(), Stammdaten.Kontakte().Where(k => k.Aktiv && k.IstLieferant).Select(k => k.Name).ToList());
            return await Task.Run(() => Belegangaben.Lesen(text, Heute, namen, u.Name, u.Inhaber));
        }
        // Zum Beispiel, weil der Tresor inzwischen gesperrt ist.
        catch (Exception) { return Belegangaben.Keine; }
    }

    public ERechnung? ERechnung(Beleg beleg) => beleg.IstPdf || beleg.IstXml ? Leser.Lesen(Belege.Inhalt(beleg)) : null;

    /// <summary>Unbezahlte Ausgabe mit den Angaben einer empfangenen E-Rechnung. Die Kategorie wählt der Benutzer.</summary>
    public BuchungBearbeiten Neu(ERechnung e, Beleg beleg)
    {
        var klein = IstKleinunternehmer(e.Datum ?? Heute);
        var vorzeichen = e.IstGutschrift ? -1 : 1;
        var positionen = e.Steuern.Select(s =>
        {
            var fall = s.Art switch
            {
                "S" when !klein => Steuerfall.Steuerpflichtig,
                "K" => Steuerfall.ErwerbEu,
                "AE" => e.Verkaeufer.Land is "DE" or "" ? Steuerfall.ReverseChargeSonstige : Steuerfall.ReverseChargeEu,
                _ => Steuerfall.Ohne,
            };
            var satz = fall == Steuerfall.Steuerpflichtig ? s.Satz ?? 0 : fall.SteuerZusaetzlich() ? 19 : 0;
            var betrag = Geldbetrag.AusEuro(vorzeichen * (fall.SteuerZusaetzlich() ? s.Netto : s.Netto + s.Steuer));
            return new Position(null, null, betrag, fall, satz, fall == Steuerfall.Steuerpflichtig ? Geldbetrag.AusEuro(vorzeichen * s.Steuer) : Steuerrechnung.Fuer(fall, betrag, satz));
        }).ToList();
        if (positionen.Count == 0) positionen.Add(new(null, null, Geldbetrag.AusEuro(vorzeichen * e.Brutto), Steuerfall.Ohne, 0, default));
        var v = e.Verkaeufer;
        return new(this, new Buchung(0, Buchungsart.Ausgabe, null, "", positionen, Belegdatum: e.Datum ?? Heute, Leistungsdatum: e.LeistungBis, Belegnummer: e.Nummer), [beleg])
        {
            SteuerVorgegeben = true,
            KontaktVorlage = new Kontakt(0, v.Name, false, true, "", v.Strasse, v.Plz, v.Ort, v.Land.Length == 2 ? v.Land : "DE", Pruefziffern.UstIdGueltig(v.UstId) ? v.UstId : "", v.Email),
            Kontakt = v.Name,
        };
    }

    public BuchungBearbeiten Oeffnen(long id, Navigation.Unterseite? vorher = null) => new(this, Buchungen.Lesen(id), Belege.ZuBuchung(id)) { Vorher = vorher };
}
