using System.Globalization;
using System.Text.RegularExpressions;

namespace Prototyp.Dienste;

public static partial class Geld
{
    public static readonly CultureInfo Deutsch = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>
    /// Liest "1.234,56", "12,5" und "12.50" als Cent. Der Punkt gilt nur dann als Dezimalzeichen,
    /// wenn ihm höchstens zwei Ziffern folgen, denn manche Android-Tastaturen bieten kein Komma an.
    /// </summary>
    public static bool Lesen(string? text, out long cent)
    {
        cent = 0;
        var t = (text ?? "").Replace("€", "").Trim();
        if (PunktDezimal().IsMatch(t)) t = t.Replace('.', ',');
        else if (!Gueltig().IsMatch(t)) return false;
        if (!decimal.TryParse(t.Replace(".", ""), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, Deutsch, out var wert)) return false;
        if (Math.Abs(wert) > 1_000_000_000_000m) return false;
        cent = (long)(wert * 100);
        return true;
    }

    public static string Text(long cent) => (cent / 100m).ToString("N2", Deutsch) + " €";

    [GeneratedRegex(@"^-?\d+\.\d{1,2}$")] private static partial Regex PunktDezimal();
    [GeneratedRegex(@"^-?(\d+|\d{1,3}(\.\d{3})+)(,\d{1,2})?$")] private static partial Regex Gueltig();
}
