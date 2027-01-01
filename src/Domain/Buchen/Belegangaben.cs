using System.Globalization;
using System.Text.RegularExpressions;

namespace OwnLedger.Domain.Buchen;

/// <summary>
/// Was sich aus dem Text eines Belegs ablesen lässt. Nur ein Vorschlag, den der Benutzer vergleichen muss:
/// Die Texterkennung verliest sich, und jeder Beleg ist anders aufgebaut. Was unklar ist, bleibt leer.
/// </summary>
public sealed partial record Belegangaben(Geldbetrag? Betrag, DateOnly? Datum, string Lieferant)
{
    private const int HoechstensZeilen = 2000, HoechstensZeichen = 300;

    public static readonly Belegangaben Keine = new(null, null, "");

    public bool Leer => this == Keine;

    /// <param name="text">Text des Belegs, eine Zeile je Zeile des Belegs.</param>
    /// <param name="bekannte">Namen bekannter Lieferanten. Steht einer im Text, gewinnt er.</param>
    /// <param name="eigene">Eigener Name und Firma. Sie stehen als Empfänger auf fast jeder Rechnung.</param>
    public static Belegangaben Lesen(string text, DateOnly heute, IEnumerable<string> bekannte, params string[] eigene)
    {
        List<string> zeilen = [.. text.Split('\n').Select(z => Leerraum().Replace(z, " ").Trim()).Where(z => z.Length > 0).Take(HoechstensZeilen).Select(z => z.Length > HoechstensZeichen ? z[..HoechstensZeichen] : z)];
        return zeilen.Count == 0 ? Keine : new(BetragFinden(zeilen), DatumFinden(zeilen, heute), LieferantFinden(zeilen, bekannte, [.. eigene.Where(e => e.Trim().Length > 2)]));
    }

    private static Geldbetrag? BetragFinden(List<string> zeilen)
    {
        // Umgerechnet wird nicht, also hilft ein Betrag in fremder Währung nicht weiter.
        if (zeilen.Any(z => Fremdwaehrung().IsMatch(z)) && !zeilen.Any(z => Euro().IsMatch(z))) return null;
        foreach (var wort in new[] { Endbetrag(), Summe(), Bezahlt() })
        {
            var treffer = new List<decimal>();
            for (var i = 0; i < zeilen.Count; i++)
            {
                foreach (Match m in wort.Matches(zeilen[i]))
                {
                    var rest = zeilen[i][m.Index..];
                    var betraege = Betraege(rest);
                    var davor = betraege.Count > 0 ? rest[..Zahl().Match(rest).Index] : rest;
                    if (Teilbetrag().IsMatch(davor) && !Inklusive().IsMatch(davor)) continue;
                    // Manche Texterkennung liefert die Spalte mit den Beträgen als eigene Zeilen.
                    if (betraege.Count == 0 && i + 1 < zeilen.Count && NurBetrag().IsMatch(zeilen[i + 1])) betraege = Betraege(zeilen[i + 1]);
                    treffer.AddRange(betraege.Where(b => b != 0));
                }
            }
            if (treffer.Count > 0) return Geldbetrag.AusEuro(treffer.MaxBy(Math.Abs));
        }
        // Ohne Stichwort zählt nur, was deutlich ist: der größte Betrag, wenn er mehrfach dasteht, etwa als Summe und als Kartenzahlung.
        var alle = zeilen.Where(z => !Datumsangabe().IsMatch(z)).SelectMany(Betraege).ToList();
        return alle.Count > 1 && alle.Max() is > 0 and var groesster && alle.Count(b => b == groesster) > 1 ? Geldbetrag.AusEuro(groesster) : null;
    }

    private static List<decimal> Betraege(string zeile) => [.. Zahl().Matches(zeile).Select(m =>
    {
        var ziffern = m.Value.Replace(" ", "");
        var wert = decimal.Parse(ziffern[..^3].Replace(".", "").Replace(",", "") + "." + ziffern[^2..], NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        return wert;
    }).Where(w => Math.Abs(w) < 10_000_000)];

    private static DateOnly? DatumFinden(List<string> zeilen, DateOnly heute)
    {
        foreach (var wort in new[] { Belegdatum(), Datumswort() })
            for (var i = 0; i < zeilen.Count; i++)
                if (wort.Match(zeilen[i]) is { Success: true } m)
                {
                    if (Daten(zeilen[i][m.Index..], heute) is [var tag, ..]) return tag;
                    // Überschriften stehen oft über ihren Werten.
                    if (i + 1 < zeilen.Count && !AnderesDatum().IsMatch(zeilen[i + 1]) && Daten(zeilen[i + 1], heute) is [var darunter]) return darunter;
                }
        return zeilen.Where(z => !AnderesDatum().IsMatch(z)).SelectMany(z => Daten(z, heute)).Select(d => (DateOnly?)d).FirstOrDefault();
    }

    private static List<DateOnly> Daten(string zeile, DateOnly heute)
    {
        var daten = new List<DateOnly>();
        foreach (Match m in Datumsangabe().Matches(zeile))
        {
            var (t, j) = (int.Parse(m.Groups["t"].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups["j"].Value, CultureInfo.InvariantCulture));
            var monat = m.Groups["m"].Value;
            var nummer = char.IsDigit(monat[0]) ? int.Parse(monat, CultureInfo.InvariantCulture) : Array.IndexOf(Monate, monat[..3].ToLowerInvariant()) / 3 + 1;
            if (j < 100) j += 2000;
            if (j < 2000 || nummer is < 1 or > 12 || t < 1 || t > DateTime.DaysInMonth(j, nummer)) continue;
            var tag = new DateOnly(j, nummer, t);
            // Ein Datum in der Zukunft ist ein Verleser oder eine Frist.
            if (tag <= heute.AddDays(1) && tag >= heute.AddYears(-10)) daten.Add(tag);
        }
        return daten;
    }

    /// <summary>Je Monat drei Schreibweisen: deutsch, abweichend, englisch.</summary>
    private static readonly string[] Monate =
    [
        "jan", "jän", "jan", "feb", "feb", "feb", "mär", "mrz", "mar", "apr", "apr", "apr", "mai", "mai", "may", "jun", "jun", "jun",
        "jul", "jul", "jul", "aug", "aug", "aug", "sep", "sep", "sep", "okt", "okt", "oct", "nov", "nov", "nov", "dez", "dez", "dec",
    ];

    private static string LieferantFinden(List<string> zeilen, IEnumerable<string> bekannte, string[] eigene)
    {
        bool Eigen(string name) => eigene.Any(e => name.Contains(e.Trim(), StringComparison.OrdinalIgnoreCase) || e.Contains(name, StringComparison.OrdinalIgnoreCase));
        var bekannt = bekannte.Select(b => b.Trim()).Where(b => b.Length > 2 && !Eigen(b)).OrderByDescending(b => b.Length)
            .FirstOrDefault(b => zeilen.Any(z => EnthaeltWort(z, b)));
        if (bekannt is not null) return bekannt;

        foreach (var zeile in zeilen)
        {
            // Der eigene Name kann in derselben Zeile links neben dem Absender stehen.
            var rest = eigene.Aggregate(zeile, (z, e) => z.Replace(e.Trim(), "|", StringComparison.OrdinalIgnoreCase));
            if (!NichtAbsender().IsMatch(rest) && Firma().Match(rest) is { Success: true } m && !Eigen(m.Value)) return m.Value.Trim();
        }
        // Auf Kassenbons steht der Laden ganz oben, oft ohne Rechtsform.
        foreach (var zeile in zeilen.Take(3))
        {
            var name = zeile.Trim([.. " .,:;|*#=-_~'\"<>()[]"]);
            if (name.Length is >= 3 and <= 50 && name.Count(c => char.IsLetter(c) || c == ' ') >= name.Length * 0.8 && name.Count(char.IsLetter) >= 3 && char.IsUpper(name[0]) && !KeinName().IsMatch(name) && !Eigen(name)) return name;
        }
        return "";
    }

    private static bool EnthaeltWort(string zeile, string wort)
    {
        for (var i = zeile.IndexOf(wort, StringComparison.OrdinalIgnoreCase); i >= 0; i = zeile.IndexOf(wort, i + 1, StringComparison.OrdinalIgnoreCase))
            if ((i == 0 || !char.IsLetterOrDigit(zeile[i - 1])) && (i + wort.Length == zeile.Length || !char.IsLetterOrDigit(zeile[i + wort.Length]))) return true;
        return false;
    }

    [GeneratedRegex(@"\s+")] private static partial Regex Leerraum();

    // Betrag mit zwei Nachkommastellen, kein Prozentsatz und kein Teil eines Datums oder einer längeren Nummer.
    [GeneratedRegex(@"(?<![\d.,]|\d-)-?(?:\d{1,3}(?:\.\d{3})+,\s?\d\d|\d{1,3}(?:,\d{3})+\.\d\d|\d+,\s?\d\d|\d+\.\d\d)(?![\d%]|[.,:]\d|\.\s?\d|\s%)")] private static partial Regex Zahl();
    [GeneratedRegex(@"^[^\p{L}\d]*(?:EUR|€)?\s*-?[\d.,]+\s*(?:EUR|€)?[^\p{L}\d]*$", RegexOptions.IgnoreCase)] private static partial Regex NurBetrag();
    [GeneratedRegex(@"\b(?:USD|GBP|CHF)\b|[$£]")] private static partial Regex Fremdwaehrung();
    [GeneratedRegex(@"€|\bEUR|\bEuro\b", RegexOptions.IgnoreCase)] private static partial Regex Euro();

    [GeneratedRegex(@"\b(?:zu\s+zahlen|zu\s+zahlender\s+betrag|zahlbetrag|zahlungsbetrag|(?:rechnungs|gesamt|end|brutto)-?(?:betrag|summe|preis)|grand\s+total|amount\s+(?:due|paid)|total\s+(?:due|amount))", RegexOptions.IgnoreCase)] private static partial Regex Endbetrag();
    [GeneratedRegex(@"\b(?:summe|gesamt|total|brutto)\b", RegexOptions.IgnoreCase)] private static partial Regex Summe();
    [GeneratedRegex(@"\b(?:betrag|bezahlt|kartenzahlung|girocard|ec-?karte)\b", RegexOptions.IgnoreCase)] private static partial Regex Bezahlt();
    [GeneratedRegex(@"netto|steuer|\bm\w?st|\bust\b|\bvat\b|\btax\b|rabatt|erspar|gespart|artikel|menge|punkte|gewicht|skonto|excl|exkl|ohne|\bzzgl", RegexOptions.IgnoreCase)] private static partial Regex Teilbetrag();
    [GeneratedRegex(@"ink?l|einschl|brutto", RegexOptions.IgnoreCase)] private static partial Regex Inklusive();

    [GeneratedRegex(@"(?<![\d.])(?:(?<t>\d{1,2})\.\s?(?<m>\d{1,2})\.\s?(?<j>20\d\d|\d\d)|(?<t>\d{1,2})[/-](?<m>\d{1,2})[/-](?<j>20\d\d)|(?<j>20\d\d)-(?<m>\d\d)-(?<t>\d\d)|(?<t>\d{1,2})\.?\s?(?<m>jan|jän|feb|mär|mrz|mar|apr|mai|may|jun|jul|aug|sep|okt|oct|nov|dez|dec)\p{L}*\.?,?\s?(?<j>20\d\d)|\b(?<m>jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)[a-z]*\.?\s(?<t>\d{1,2}),?\s(?<j>20\d\d))(?!\d)", RegexOptions.IgnoreCase)] private static partial Regex Datumsangabe();
    [GeneratedRegex(@"(?:rechnungs|beleg|ausstellungs)-?datum|datum\s+der\s+rechnung|rechnung\s+vom|invoice\s+date|date\s+of\s+issue", RegexOptions.IgnoreCase)] private static partial Regex Belegdatum();
    [GeneratedRegex(@"\b(?:datum|date)\b", RegexOptions.IgnoreCase)] private static partial Regex Datumswort();
    [GeneratedRegex(@"fällig|faellig|zahlbar|\bbis\b|liefer|leistung|bestell|auftrag|gültig|geburt|zeitraum|\bdue\b|order|abrechnungs|stand\b", RegexOptions.IgnoreCase)] private static partial Regex AnderesDatum();

    [GeneratedRegex(@"\p{Lu}[\p{L}\d&.+'’/ -]{0,60}?[\p{L}\d.]\s(?:(?i:gmbh|mbh)(?:\s?&\s?(?i:co)\.?\s?(?i:kgaa|kg|ohg))?|AG\s?&\s?Co\.?\s?KG(?:aA)?|(?:UG|KG|OHG|GbR|AG|SE|eG|PartG|KGaA|Ltd|Limited|LLC|Inc|BV|B\.V\.|S\.à\s?r\.l\.|e\.\s?K\.|e\.\s?V\.))(?![\p{L}\d])")] private static partial Regex Firma();
    [GeneratedRegex(@"\bbank\b|sparkasse|komplement|gesellschafter|geschäftsführ|verwaltungs|amtsgericht|\bhrb\b|c/o|versand|zahlung|payment", RegexOptions.IgnoreCase)] private static partial Regex NichtAbsender();
    [GeneratedRegex(@"rechnung|quittung|beleg|\bbon\b|kassenbon|kopie|kunde|seite|\btel|www|herr|frau|ihre?\b|vielen|dank|willkommen|datum|invoice|receipt|bestell|lieferschein|betrag|summe|angebot|straße|strasse|\bstr\b|uhr\b", RegexOptions.IgnoreCase)] private static partial Regex KeinName();
}
