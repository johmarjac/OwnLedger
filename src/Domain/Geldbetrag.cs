namespace Buchhaltung.Domain;

/// <summary>Betrag in Euro, gespeichert als ganze Cent. Gleitkommazahlen sind bewusst nicht vorgesehen.</summary>
public readonly record struct Geldbetrag(long Cent) : IComparable<Geldbetrag>
{
    public static readonly Geldbetrag Null = default;

    /// <summary>Kaufmännische Rundung: ab einem halben Cent weg von der Null.</summary>
    public static Geldbetrag AusEuro(decimal euro) =>
        new(checked((long)Math.Round(euro * 100m, MidpointRounding.AwayFromZero)));

    public decimal Euro => Cent / 100m;

    public static Geldbetrag operator +(Geldbetrag a, Geldbetrag b) => new(checked(a.Cent + b.Cent));

    public static Geldbetrag operator -(Geldbetrag a, Geldbetrag b) => new(checked(a.Cent - b.Cent));

    public static Geldbetrag operator -(Geldbetrag a) => new(checked(-a.Cent));

    public int CompareTo(Geldbetrag other) => Cent.CompareTo(other.Cent);
}
