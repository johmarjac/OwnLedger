using OwnLedger.Domain.Stammdaten;

namespace OwnLedger.Domain.Steuern;

/// <param name="Leistung">Sonstige Leistung nach § 3a Abs. 2 UStG, sonst eine innergemeinschaftliche Lieferung.</param>
/// <param name="Betrag">Summe der Bemessungsgrundlagen in vollen Euro.</param>
public sealed record ZmZeile(string UstId, string Name, bool Leistung, Geldbetrag Betrag, IReadOnlyList<UstPosten> Posten);

/// <summary>Zusammenfassende Meldung nach § 18a UStG. Dreiecksgeschäfte und Konsignationslager kennt OwnLedger nicht.</summary>
public sealed record ZusammenfassendeMeldung(Steuerzeitraum Zeitraum, IReadOnlyList<ZmZeile> Zeilen, IReadOnlyList<string> Hinweise)
{
    /// <summary>Grenze für die vierteljährliche Meldung von Lieferungen, § 18a Abs. 1 Satz 2 UStG.</summary>
    public static readonly Geldbetrag Vierteljahresgrenze = Geldbetrag.AusEuro(50_000);

    /// <summary>Bis zum 25. Tag nach Ablauf des Zeitraums. Eine Dauerfristverlängerung gilt hier nicht.</summary>
    public static DateOnly Faellig(Steuerzeitraum zeitraum) => Steuerzeitraum.Werktag(zeitraum.Bis.AddDays(25));

    /// <param name="umsaetze">Umsatzsteuer desselben Zeitraums. § 18b UStG ordnet diese Umsätze dort genauso zu wie § 18a Abs. 8 hier.</param>
    /// <param name="lieferungen">Summe der Lieferungen je Vierteljahr: das laufende und die vier davor.</param>
    public static ZusammenfassendeMeldung Berechnen(Umsatzsteuer umsaetze, Func<UstPosten, (string Name, string UstId)> kunde, IEnumerable<Geldbetrag> lieferungen, IReadOnlyList<Steuerstatus> status)
    {
        var zeitraum = umsaetze.Zeitraum;
        var zeilen = umsaetze.Posten.Where(p => p.Feld is UstFeld.LieferungEu or UstFeld.LeistungEu)
            .GroupBy(p => (UstId: Pruefziffern.OhneLeerzeichen(kunde(p).UstId), Leistung: p.Feld == UstFeld.LeistungEu, Unbekannt: kunde(p).UstId.Length == 0 ? kunde(p).Name : ""))
            .Select(g => new ZmZeile(g.Key.UstId, kunde(g.Last()).Name, g.Key.Leistung, Geldbetrag.AusEuro(decimal.Round(new Geldbetrag(g.Sum(p => p.Grundlage.Cent)).Euro, 0, MidpointRounding.AwayFromZero)), [.. g]))
            .OrderBy(z => z.UstId, StringComparer.Ordinal).ThenBy(z => z.Leistung).ToList();

        var hinweise = new List<string>();
        if (zeilen.Any(z => z.UstId.Length == 0)) hinweise.Add("Bei mindestens einem Kunden fehlt die USt-IdNr. Trage sie beim Kontakt ein, sonst lässt sich der Umsatz nicht melden.");
        if (zeilen.Any(z => z.UstId.StartsWith("DE", StringComparison.Ordinal))) hinweise.Add("Ein Kunde hat eine deutsche USt-IdNr. Solche Umsätze gehören nicht in diese Meldung. Prüfe die Buchung.");
        if (zeilen.Any(z => z.Betrag.Cent < 0)) hinweise.Add("Ein negativer Betrag entsteht durch ein Storno oder eine Minderung aus einem früheren Zeitraum.");
        if (zeitraum.Art != Voranmeldung.Monatlich && lieferungen.Any(l => l.Cent > Vierteljahresgrenze.Cent)) hinweise.Add("In diesem oder einem der vier Vierteljahre davor lagen deine Lieferungen über 50.000 €. Dann ist die Meldung für Lieferungen monatlich fällig (§ 18a Abs. 1 UStG).");
        if (zeitraum.Art == Voranmeldung.Monatlich && zeitraum.Nummer % 3 != 0 && zeilen.Any(z => z.Leistung)) hinweise.Add("Sonstige Leistungen musst du erst mit dem letzten Monat des Vierteljahres melden. Du darfst es schon jetzt, wenn du das dem Bundeszentralamt anzeigst (§ 18a Abs. 2 und 3 UStG).");
        if (zeitraum.Art == Voranmeldung.Keine) hinweise.Add("Einmal im Jahr zu melden ist nur erlaubt, wenn du von Voranmeldungen befreit bist und unter den Grenzen des § 18a Abs. 9 UStG bleibst.");
        if (zeilen.Count > 0 && Steuerstatus.Am(status, zeitraum.Bis) is { Besteuerung: Besteuerung.Kleinunternehmer }) hinweise.Add("Kleinunternehmer geben keine Zusammenfassende Meldung ab (§ 18a Abs. 4 UStG).");
        return new(zeitraum, zeilen, hinweise);
    }
}
