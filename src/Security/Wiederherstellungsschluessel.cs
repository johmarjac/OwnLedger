using System.Security.Cryptography;
using System.Text;

namespace OwnLedger.Security;

/// <summary>
/// 160 Bit Zufall in Crockford-Base32 (ohne I, L, O und U) plus vier Prüfzeichen, damit Tippfehler sofort auffallen.
/// </summary>
internal static class Wiederherstellungsschluessel
{
    private const string Zeichen = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private const int Nutzzeichen = 32;
    private const int Pruefzeichen = 4;

    public static string Erzeugen()
    {
        var text = new StringBuilder();
        for (var i = 0; i < Nutzzeichen; i++) text.Append(Zeichen[RandomNumberGenerator.GetInt32(Zeichen.Length)]);
        text.Append(Pruefsumme(text.ToString()));
        return string.Join('-', text.ToString().Chunk(4).Select(c => new string(c)));
    }

    /// <summary>Einheitliche Schreibweise ohne Trenner oder null, wenn die Eingabe kein gültiger Schlüssel ist.</summary>
    public static string? Normalisieren(string eingabe)
    {
        var text = new StringBuilder();
        foreach (var roh in eingabe.ToUpperInvariant())
        {
            if (roh is '-' or '–' or ' ' or '\r' or '\n' or '\t') continue;
            var c = roh switch { 'O' => '0', 'I' or 'L' => '1', _ => roh };
            if (!Zeichen.Contains(c)) return null;
            text.Append(c);
        }
        if (text.Length != Nutzzeichen + Pruefzeichen) return null;
        var ganz = text.ToString();
        return Pruefsumme(ganz[..Nutzzeichen]) == ganz[Nutzzeichen..] ? ganz[..Nutzzeichen] : null;
    }

    private static string Pruefsumme(string text) =>
        new([.. SHA256.HashData(Encoding.ASCII.GetBytes(text)).Take(Pruefzeichen).Select(b => Zeichen[b % Zeichen.Length])]);
}
