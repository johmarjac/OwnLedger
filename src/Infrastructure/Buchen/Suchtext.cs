using System.Globalization;
using OwnLedger.Domain;

namespace OwnLedger.Infrastructure.Buchen;

internal static class Suchtext
{
    private static readonly CultureInfo Deutsch = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>Alle Wörter der Suche müssen irgendwo vorkommen, ohne Rücksicht auf Groß- und Kleinschreibung.</summary>
    public static bool Passt(string suche, params string[] felder) =>
        suche.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(wort => felder.Any(f => Deutsch.CompareInfo.IndexOf(f, wort, CompareOptions.IgnoreCase) >= 0));

    public static string Betrag(Geldbetrag betrag) => betrag.Euro.ToString("0.00", Deutsch) + " " + betrag.Euro.ToString("N2", Deutsch);
}
