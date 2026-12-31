using OwnLedger.Domain.Stammdaten;
using OwnLedger.Domain.Steuern;

namespace OwnLedger.Domain.Buchen;

public enum Buchungsart { Einnahme, Ausgabe, Privateinlage, Privatentnahme, Umbuchung }

/// <summary>Teil einer Buchung mit eigener Kategorie und Steuer.</summary>
/// <param name="Betrag">Gezahlter Betrag. Bei enthaltener Steuer ist das der Bruttobetrag. Negativ bei Erstattungen.</param>
/// <param name="Steuer">Enthaltene oder zusätzlich geschuldete Steuer. Darf vom Rechenwert abweichen, weil der Beleg gilt.</param>
/// <param name="PrivatProzent">Privat genutzter Teil. Er zählt weder als Betriebsausgabe noch als Vorsteuer.</param>
public sealed record Position(long? KategorieId, long? BereichId, Geldbetrag Betrag, Steuerfall Steuerfall, decimal Satz, Geldbetrag Steuer, int PrivatProzent = 0)
{
    public Geldbetrag Netto => Steuerfall is Steuerfall.Steuerpflichtig or Steuerfall.Einfuhrumsatzsteuer ? Betrag - Steuer : Betrag;
}

/// <param name="Datum">Tag der Zahlung. Leer bei einer erfassten, aber noch nicht bezahlten Ausgabe.</param>
/// <param name="Belegdatum">Datum der Rechnung, maßgeblich für die Vorsteuer.</param>
/// <param name="Leistungsdatum">Tag der Leistung, maßgeblich bei Soll-Versteuerung.</param>
/// <param name="EurJahr">Abweichendes Jahr für regelmäßig wiederkehrende Zahlungen um den Jahreswechsel, § 11 EStG.</param>
/// <param name="Fest">Festgeschrieben. Danach ist nur noch ein Storno möglich.</param>
public sealed record Buchung(
    long Id, Buchungsart Art, DateOnly? Datum, string Text, IReadOnlyList<Position> Positionen,
    long? GeldkontoId = null, long? GegenkontoId = null, long? KontaktId = null,
    DateOnly? Belegdatum = null, DateOnly? Leistungsdatum = null, string Belegnummer = "", int? EurJahr = null,
    bool Fest = false, long? StornoVon = null, long? StorniertDurch = null, long? RechnungId = null)
{
    public Geldbetrag Betrag => new(Positionen.Sum(p => p.Betrag.Cent));

    public bool IstBetrieblich => Art is Buchungsart.Einnahme or Buchungsart.Ausgabe;

    /// <summary>Ohne Zahlungsweg, zum Beispiel Abschreibungen oder private Nutzung.</summary>
    public bool OhneZahlung => Datum is not null && GeldkontoId is null;

    /// <summary>Wirkung auf ein Geldkonto.</summary>
    public Geldbetrag Wirkung(long geldkonto) => new(
        (GeldkontoId == geldkonto ? (Art is Buchungsart.Einnahme or Buchungsart.Privateinlage ? Betrag.Cent : -Betrag.Cent) : 0)
        + (Art == Buchungsart.Umbuchung && GegenkontoId == geldkonto ? Betrag.Cent : 0));

    /// <summary>Gegenbuchung mit umgekehrten Beträgen am selben Tag, damit derselbe Zeitraum wieder stimmt.</summary>
    public Buchung Storno() => this with
    {
        Id = 0,
        Text = "Storno: " + Text,
        Fest = true,
        StornoVon = Id,
        StorniertDurch = null,
        Positionen = [.. Positionen.Select(p => p with { Betrag = -p.Betrag, Steuer = -p.Steuer })],
    };

    /// <summary>Liefert alle Verstöße in verständlicher Form, leer wenn alles stimmt.</summary>
    public IReadOnlyList<string> Pruefen()
    {
        var fehler = new List<string>();
        if (string.IsNullOrWhiteSpace(Text)) fehler.Add("Bitte gib eine Beschreibung ein.");
        if (Text.Length > 500) fehler.Add("Die Beschreibung ist zu lang.");
        if (Positionen.Count == 0 || Betrag == Geldbetrag.Null) fehler.Add("Bitte gib einen Betrag ein.");
        if (Datum is { Year: < 2000 or > 2100 } || Belegdatum is { Year: < 2000 or > 2100 } || Leistungsdatum is { Year: < 2000 or > 2100 }) fehler.Add("Bitte prüfe das Datum.");
        if (Datum is null && Art != Buchungsart.Ausgabe) fehler.Add("Nur Ausgaben dürfen noch unbezahlt sein.");
        if (Datum is null && Belegdatum is null) fehler.Add("Eine unbezahlte Ausgabe braucht ein Belegdatum.");
        if (Datum is null && GeldkontoId is not null) fehler.Add("Eine unbezahlte Ausgabe hat noch kein Geldkonto.");
        if (EurJahr is { } jahr && (Datum is not { } tag || Math.Abs(jahr - tag.Year) > 1)) fehler.Add("Das abweichende Steuerjahr muss direkt neben dem Jahr der Zahlung liegen.");

        if (IstBetrieblich)
        {
            if (Positionen.Any(p => p.KategorieId is null)) fehler.Add("Bitte wähle eine Kategorie.");
            if (Positionen.Any(p => p.PrivatProzent is < 0 or > 100)) fehler.Add("Der private Anteil liegt zwischen 0 und 100 Prozent.");
            if (Art == Buchungsart.Einnahme && Positionen.Any(p => p.PrivatProzent != 0)) fehler.Add("Einen privaten Anteil gibt es nur bei Ausgaben.");
            if (Positionen.Any(p => !(Art == Buchungsart.Einnahme ? p.Steuerfall.ErlaubtBeiEinnahme() : p.Steuerfall.ErlaubtBeiAusgabe()))) fehler.Add("Der Steuerfall passt nicht zur Buchungsart.");
            if (Positionen.Any(p => p.Satz is < 0 or > 100)) fehler.Add("Der Steuersatz ist ungültig.");
            // Der Beleg darf durch Rundung je Einzelposten abweichen, aber nicht beliebig.
            if (Positionen.Any(p => Math.Abs(Steuerrechnung.Fuer(p.Steuerfall, p.Betrag, p.Satz).Cent - p.Steuer.Cent) > Math.Max(5, Math.Abs(p.Betrag.Cent) / 1000)))
                fehler.Add("Der Steuerbetrag passt nicht zum Steuersatz.");
        }
        else
        {
            if (GeldkontoId is null) fehler.Add("Bitte wähle ein Geldkonto.");
            if (Positionen is not [{ KategorieId: null, Steuerfall: Steuerfall.Ohne, Steuer.Cent: 0, PrivatProzent: 0 }]) fehler.Add("Private Buchungen und Umbuchungen haben keine Kategorie und keine Steuer.");
            if (StornoVon is null && Betrag.Cent < 0) fehler.Add("Der Betrag muss größer als null sein.");
        }
        if (Art == Buchungsart.Umbuchung && (GegenkontoId is null || GegenkontoId == GeldkontoId)) fehler.Add("Bitte wähle zwei verschiedene Geldkonten.");
        if (Art != Buchungsart.Umbuchung && GegenkontoId is not null) fehler.Add("Nur Umbuchungen haben ein Zielkonto.");
        return fehler;
    }
}

public enum Rhythmus { Monatlich, Vierteljaehrlich, Halbjaehrlich, Jaehrlich }

/// <summary>Regelmäßige Buchung. Fällige Termine werden vorgeschlagen und erst auf Bestätigung gebucht.</summary>
/// <param name="Beginn">Erster Termin. Alle weiteren rechnen von hier, damit der 31. nicht schrittweise auf den 28. rutscht.</param>
/// <param name="Gebucht">Anzahl der bereits erledigten Termine.</param>
public sealed record Wiederholung(long Id, Buchung Vorlage, Rhythmus Rhythmus, DateOnly Beginn, DateOnly? Ende, int Gebucht)
{
    public DateOnly NaechsterTermin => Termin(Gebucht);

    public bool Beendet => Ende is { } e && NaechsterTermin > e;

    public DateOnly Termin(int nummer) => Beginn.AddMonths(nummer * Rhythmus switch
    {
        Rhythmus.Monatlich => 1,
        Rhythmus.Vierteljaehrlich => 3,
        Rhythmus.Halbjaehrlich => 6,
        _ => 12,
    });

    public IEnumerable<DateOnly> Faellig(DateOnly heute)
    {
        for (var n = Gebucht; Termin(n) <= heute && (Ende is null || Termin(n) <= Ende); n++) yield return Termin(n);
    }

    public Buchung BuchungAm(DateOnly tag) => Vorlage with { Id = 0, Datum = tag, Belegdatum = null, Leistungsdatum = null, EurJahr = null, Fest = false };
}
