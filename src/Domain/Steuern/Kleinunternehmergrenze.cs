using OwnLedger.Domain.Buchen;
using OwnLedger.Domain.Stammdaten;

namespace OwnLedger.Domain.Steuern;

public enum Grenzstufe { Ruhig, Nah, Ueberschritten }

/// <summary>Stand der Umsatzgrenzen nach § 19 Abs. 1 UStG in der Fassung ab 2025.</summary>
/// <param name="Vorjahr">Gesamtumsatz des Vorjahres nach § 19 Abs. 2 UStG.</param>
/// <param name="Laufend">Gesamtumsatz des laufenden Jahres.</param>
public sealed record Kleinunternehmergrenze(int Jahr, Geldbetrag Vorjahr, Geldbetrag Laufend)
{
    public static readonly Geldbetrag GrenzeVorjahr = new(25_000_00);
    public static readonly Geldbetrag GrenzeLaufend = new(100_000_00);

    /// <summary>Im Vorjahr schon überschritten: Der Status gilt dieses Jahr nicht.</summary>
    public bool VorjahrUeberschritten => Vorjahr.Cent > GrenzeVorjahr.Cent;

    /// <summary>Ab dem Umsatz, der diese Grenze überschreitet, gilt sofort die Regelbesteuerung.</summary>
    public bool SofortUeberschritten => Laufend.Cent > GrenzeLaufend.Cent;

    /// <summary>Im nächsten Jahr entfällt der Status.</summary>
    public bool NaechstesJahrUeberschritten => Laufend.Cent > GrenzeVorjahr.Cent;

    public Grenzstufe Stufe => VorjahrUeberschritten || NaechstesJahrUeberschritten ? Grenzstufe.Ueberschritten : Laufend.Cent * 10 >= GrenzeVorjahr.Cent * 8 ? Grenzstufe.Nah : Grenzstufe.Ruhig;

    public static Kleinunternehmergrenze Berechnen(int jahr, IEnumerable<Buchung> buchungen, IEnumerable<Kategorie> kategorien)
    {
        var posten = kategorien.ToDictionary(k => k.Id, k => k.Posten);
        // Vereinnahmte Entgelte steuerbarer Umsätze, ohne Anlagevermögen und ohne die meisten steuerfreien Umsätze.
        long umsatz(int j) => buchungen.Where(b => b.Art == Buchungsart.Einnahme && b.Datum?.Year == j).SelectMany(b => b.Positionen)
            .Where(p => posten[p.KategorieId!.Value] is not (EurPosten.AnlagenVerkauf or EurPosten.UmsatzsteuerErstattung)
                && p.Steuerfall is Steuerfall.Kleinunternehmer or Steuerfall.Steuerpflichtig or Steuerfall.Ausfuhr or Steuerfall.LieferungEu or Steuerfall.EmpfaengerSchuldet)
            .Sum(p => p.Netto.Cent);
        return new(jahr, new(umsatz(jahr - 1)), new(umsatz(jahr)));
    }
}
