namespace OwnLedger.Domain.Steuern;

public enum Besteuerung { Kleinunternehmer, Regelbesteuerung }

/// <summary>Wann die Umsatzsteuer entsteht: bei Zahlung (§ 20 UStG) oder bei Leistung (§ 16 UStG).</summary>
public enum Versteuerungsart { Ist, Soll }

public enum Voranmeldung { Monatlich, Vierteljaehrlich, Keine }

/// <summary>Steuerlicher Status ab einem Datum. Der letzte Eintrag vor oder an einem Tag gilt.</summary>
public sealed record Steuerstatus(DateOnly Ab, Besteuerung Besteuerung, Versteuerungsart Versteuerung, Voranmeldung Voranmeldung)
{
    public static Steuerstatus? Am(IEnumerable<Steuerstatus> alle, DateOnly tag) => alle.Where(s => s.Ab <= tag).MaxBy(s => s.Ab);
}
