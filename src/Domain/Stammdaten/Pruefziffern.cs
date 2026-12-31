using System.Text;
using System.Text.RegularExpressions;

namespace OwnLedger.Domain.Stammdaten;

/// <summary>Formale Prüfungen. Sie finden Tippfehler, bestätigen aber nicht, dass Konto oder Nummer existieren.</summary>
public static partial class Pruefziffern
{
    public static string OhneLeerzeichen(string text) => new(text.Where(c => !char.IsWhiteSpace(c)).Select(char.ToUpperInvariant).ToArray());

    /// <summary>IBAN nach ISO 13616 mit Prüfsumme modulo 97.</summary>
    public static bool IbanGueltig(string iban)
    {
        var i = OhneLeerzeichen(iban);
        if (!IbanForm().IsMatch(i) || (i.StartsWith("DE", StringComparison.Ordinal) && i.Length != 22)) return false;
        var rest = 0;
        foreach (var c in i[4..] + i[..4])
            rest = char.IsAsciiDigit(c) ? (rest * 10 + (c - '0')) % 97 : (rest * 100 + (c - 'A' + 10)) % 97;
        return rest == 1;
    }

    /// <summary>Deutsche USt-IdNr. mit Prüfziffer (ISO 7064, MOD 11,10), andere EU-Länder nur nach Aufbau.</summary>
    public static bool UstIdGueltig(string ustId)
    {
        var u = OhneLeerzeichen(ustId);
        if (!u.StartsWith("DE", StringComparison.Ordinal)) return UstIdForm().IsMatch(u);
        if (!DeutscheUstId().IsMatch(u)) return false;
        var produkt = 10;
        for (var i = 2; i < 10; i++)
        {
            var summe = (u[i] - '0' + produkt) % 10;
            produkt = (summe == 0 ? 10 : summe) * 2 % 11;
        }
        return (11 - produkt) % 10 == u[10] - '0';
    }

    /// <summary>IBAN in Vierergruppen.</summary>
    public static string IbanLesbar(string iban)
    {
        var i = OhneLeerzeichen(iban);
        var text = new StringBuilder();
        for (var n = 0; n < i.Length; n++) text.Append(n > 0 && n % 4 == 0 ? " " : "").Append(i[n]);
        return text.ToString();
    }

    [GeneratedRegex("^[A-Z]{2}[0-9]{2}[A-Z0-9]{11,30}$")] private static partial Regex IbanForm();
    [GeneratedRegex("^DE[1-9][0-9]{8}$")] private static partial Regex DeutscheUstId();
    [GeneratedRegex("^(AT|BE|BG|CY|CZ|DK|EE|EL|ES|FI|FR|HR|HU|IE|IT|LT|LU|LV|MT|NL|PL|PT|RO|SE|SI|SK|XI)[A-Z0-9+*]{2,12}$")] private static partial Regex UstIdForm();
}
