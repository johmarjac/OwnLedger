namespace OwnLedger.Domain.Steuern;

/// <summary>Umsatzsteuerliche Einordnung einer Position. Die Namen werden gespeichert und dürfen sich nicht ändern.</summary>
public enum Steuerfall
{
    /// <summary>Steuer ist im Betrag enthalten: Umsatzsteuer bei Einnahmen, Vorsteuer bei Ausgaben.</summary>
    Steuerpflichtig,

    /// <summary>Keine Umsatzsteuer: nicht steuerbar oder ohne Ausweis, zum Beispiel Versicherungen und Rechnungen von Kleinunternehmern.</summary>
    Ohne,

    // Nur Einnahmen
    /// <summary>Umsatz als Kleinunternehmer, § 19 UStG.</summary>
    Kleinunternehmer,
    /// <summary>Steuerfrei nach § 4 UStG, ohne Recht auf Vorsteuerabzug.</summary>
    Steuerfrei,
    /// <summary>Ausfuhr in ein Drittland, § 4 Nr. 1a UStG.</summary>
    Ausfuhr,
    /// <summary>Innergemeinschaftliche Lieferung, § 4 Nr. 1b UStG.</summary>
    LieferungEu,
    /// <summary>Sonstige Leistung an ein Unternehmen im übrigen Gemeinschaftsgebiet, § 3a Abs. 2 UStG.</summary>
    LeistungEu,
    /// <summary>Leistung im Inland, für die der Empfänger die Steuer schuldet, § 13b Abs. 5 UStG.</summary>
    EmpfaengerSchuldet,
    /// <summary>Übrige Leistung mit Leistungsort im Ausland.</summary>
    LeistungAusland,

    // Nur Ausgaben
    /// <summary>Innergemeinschaftlicher Erwerb, § 1a UStG.</summary>
    ErwerbEu,
    /// <summary>Sonstige Leistung eines Unternehmens aus dem übrigen Gemeinschaftsgebiet, § 13b Abs. 1 UStG.</summary>
    ReverseChargeEu,
    /// <summary>Andere Leistung, für die wir als Empfänger die Steuer schulden, § 13b Abs. 2 UStG.</summary>
    ReverseChargeSonstige,
    /// <summary>Der ganze Betrag ist gezahlte Einfuhrumsatzsteuer.</summary>
    Einfuhrumsatzsteuer,
}

public static class Steuerfaelle
{
    private static readonly Steuerfall[] NurEinnahme =
        [Steuerfall.Kleinunternehmer, Steuerfall.Steuerfrei, Steuerfall.Ausfuhr, Steuerfall.LieferungEu, Steuerfall.LeistungEu, Steuerfall.EmpfaengerSchuldet, Steuerfall.LeistungAusland];

    private static readonly Steuerfall[] NurAusgabe =
        [Steuerfall.ErwerbEu, Steuerfall.ReverseChargeEu, Steuerfall.ReverseChargeSonstige, Steuerfall.Einfuhrumsatzsteuer];

    public static bool ErlaubtBeiEinnahme(this Steuerfall fall) => !NurAusgabe.Contains(fall);
    public static bool ErlaubtBeiAusgabe(this Steuerfall fall) => !NurEinnahme.Contains(fall);

    /// <summary>Wir schulden die Steuer selbst, sie steht nicht im gezahlten Betrag.</summary>
    public static bool SteuerZusaetzlich(this Steuerfall fall) => fall is Steuerfall.ErwerbEu or Steuerfall.ReverseChargeEu or Steuerfall.ReverseChargeSonstige;

    public static bool BrauchtSatz(this Steuerfall fall) => fall == Steuerfall.Steuerpflichtig || fall.SteuerZusaetzlich();
}

/// <summary>Steuerberechnung mit kaufmännischer Rundung auf ganze Cent.</summary>
public static class Steuerrechnung
{
    /// <summary>Im Bruttobetrag enthaltene Steuer.</summary>
    public static Geldbetrag Enthalten(Geldbetrag brutto, decimal satz) => Geldbetrag.AusEuro(brutto.Euro * satz / (100m + satz));

    /// <summary>Steuer, die auf einen Nettobetrag entsteht.</summary>
    public static Geldbetrag Aufschlag(Geldbetrag netto, decimal satz) => Geldbetrag.AusEuro(netto.Euro * satz / 100m);

    /// <summary>Steuer zu einer Position, abhängig vom Steuerfall.</summary>
    public static Geldbetrag Fuer(Steuerfall fall, Geldbetrag betrag, decimal satz) => fall switch
    {
        Steuerfall.Steuerpflichtig => Enthalten(betrag, satz),
        Steuerfall.Einfuhrumsatzsteuer => betrag,
        _ when fall.SteuerZusaetzlich() => Aufschlag(betrag, satz),
        _ => Geldbetrag.Null,
    };
}
