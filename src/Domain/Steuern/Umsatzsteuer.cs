using OwnLedger.Domain.Buchen;
using OwnLedger.Domain.Rechnungen;
using OwnLedger.Domain.Stammdaten;

namespace OwnLedger.Domain.Steuern;

public enum UstFeld
{
    Umsatz19, Umsatz7, Umsatz0, UmsatzAndere, LieferungEu, Ausfuhr, Steuerfrei,
    Erwerb19, Erwerb7, ErwerbAndere,
    LeistungEu, EmpfaengerSchuldet, LeistungAusland,
    ReverseChargeEu, ReverseChargeSonstige,
    Vorsteuer, VorsteuerErwerb, VorsteuerEinfuhr, VorsteuerReverseCharge,
}

public static class UstFelder
{
    public static string Name(this UstFeld feld) => feld switch
    {
        UstFeld.Umsatz19 => "Steuerpflichtige Umsätze zu 19 %",
        UstFeld.Umsatz7 => "Steuerpflichtige Umsätze zu 7 %",
        UstFeld.Umsatz0 => "Steuerpflichtige Umsätze zu 0 %",
        UstFeld.UmsatzAndere => "Umsätze zu anderen Steuersätzen",
        UstFeld.LieferungEu => "Innergemeinschaftliche Lieferungen an Abnehmer mit USt-IdNr.",
        UstFeld.Ausfuhr => "Weitere steuerfreie Umsätze mit Vorsteuerabzug (z. B. Ausfuhr)",
        UstFeld.Steuerfrei => "Steuerfreie Umsätze ohne Vorsteuerabzug",
        UstFeld.Erwerb19 => "Innergemeinschaftliche Erwerbe zu 19 %",
        UstFeld.Erwerb7 => "Innergemeinschaftliche Erwerbe zu 7 %",
        UstFeld.ErwerbAndere => "Innergemeinschaftliche Erwerbe zu anderen Steuersätzen",
        UstFeld.LeistungEu => "Nicht steuerbare sonstige Leistungen an Unternehmen in der EU",
        UstFeld.EmpfaengerSchuldet => "Umsätze, für die der Empfänger die Steuer schuldet (§ 13b UStG)",
        UstFeld.LeistungAusland => "Übrige nicht steuerbare Umsätze",
        UstFeld.ReverseChargeEu => "Bezogene Leistungen von Unternehmen aus der EU (§ 13b Abs. 1 UStG)",
        UstFeld.ReverseChargeSonstige => "Andere bezogene Leistungen (§ 13b Abs. 2 UStG)",
        UstFeld.Vorsteuer => "Vorsteuer aus Rechnungen",
        UstFeld.VorsteuerErwerb => "Vorsteuer aus innergemeinschaftlichem Erwerb",
        UstFeld.VorsteuerEinfuhr => "Entstandene Einfuhrumsatzsteuer",
        _ => "Vorsteuer aus Leistungen nach § 13b UStG",
    };
}

/// <param name="Grundlage">Bemessungsgrundlage in vollen Euro. Leer bei der Vorsteuer.</param>
/// <param name="Steuer">Geschuldete Steuer oder abziehbare Vorsteuer. Leer, wenn der Umsatz keine auslöst.</param>
public sealed record UstZeile(UstFeld Feld, Geldbetrag? Grundlage, Geldbetrag? Steuer);

/// <summary>Beitrag einer Buchung oder Rechnung zu einem Feld.</summary>
public sealed record UstPosten(UstFeld Feld, DateOnly Tag, string Text, Geldbetrag Grundlage, Geldbetrag Steuer, long? BuchungId, long? RechnungId);

/// <summary>Festgeschriebene Rechnung mit dem, was sich später noch an ihrem Entgelt geändert hat.</summary>
public sealed record Rechnungsumsatz(Rechnung Rechnung, DateOnly? StorniertAm = null, Geldbetrag Ausgebucht = default, DateOnly? AusgebuchtAm = null);

/// <summary>Zeitraum einer Voranmeldung oder ein ganzes Jahr.</summary>
/// <param name="Nummer">Monat oder Quartal, 0 für das ganze Jahr.</param>
public sealed record Steuerzeitraum(int Jahr, Voranmeldung Art, int Nummer)
{
    private int Monate => Art switch { Voranmeldung.Monatlich => 1, Voranmeldung.Vierteljaehrlich => 3, _ => 12 };

    public string Name => Art switch
    {
        Voranmeldung.Monatlich => Von.ToString("MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("de-DE")),
        Voranmeldung.Vierteljaehrlich => $"{Nummer}. Quartal {Jahr}",
        _ => $"Ganzes Jahr {Jahr}",
    };

    public DateOnly Von => new(Jahr, Art == Voranmeldung.Keine ? 1 : (Nummer - 1) * Monate + 1, 1);
    public DateOnly Bis => Von.AddMonths(Monate).AddDays(-1);

    /// <summary>
    /// Fällig am zehnten Tag nach Ablauf (§ 18 Abs. 1 UStG), mit Dauerfristverlängerung einen Monat später (§ 46 UStDV).
    /// Fällt das auf ein Wochenende, gilt der nächste Werktag (§ 108 Abs. 3 AO). Feiertage sind nicht berücksichtigt.
    /// </summary>
    public DateOnly Faellig(bool dauerfrist) => Werktag(new DateOnly(Bis.Year, Bis.Month, 1).AddMonths(dauerfrist ? 2 : 1).AddDays(9));

    internal static DateOnly Werktag(DateOnly tag) => tag.DayOfWeek switch { DayOfWeek.Saturday => tag.AddDays(2), DayOfWeek.Sunday => tag.AddDays(1), _ => tag };

    public Steuerzeitraum Davor => Art == Voranmeldung.Keine ? this with { Jahr = Jahr - 1 } : Fuer(Von.AddDays(-1), Art);

    public static Steuerzeitraum Fuer(DateOnly tag, Voranmeldung art) =>
        new(tag.Year, art, art switch { Voranmeldung.Monatlich => tag.Month, Voranmeldung.Vierteljaehrlich => (tag.Month + 2) / 3, _ => 0 });
}

public sealed record Umsatzsteuer(Steuerzeitraum Zeitraum, IReadOnlyList<UstPosten> Posten, IReadOnlyList<string> Hinweise)
{
    public IReadOnlyList<UstZeile> Zeilen => [.. Posten.GroupBy(p => p.Feld).OrderBy(g => g.Key).Select(g =>
    {
        // Bemessungsgrundlagen werden auf volle Euro abgerundet eingetragen, die Regelsätze rechnet das Finanzamt darauf.
        var grundlage = Geldbetrag.AusEuro(decimal.Truncate(new Geldbetrag(g.Sum(p => p.Grundlage.Cent)).Euro));
        var steuer = new Geldbetrag(g.Sum(p => p.Steuer.Cent));
        return g.Key switch
        {
            UstFeld.Umsatz19 or UstFeld.Erwerb19 => new UstZeile(g.Key, grundlage, Steuerrechnung.Aufschlag(grundlage, 19)),
            UstFeld.Umsatz7 or UstFeld.Erwerb7 => new(g.Key, grundlage, Steuerrechnung.Aufschlag(grundlage, 7)),
            UstFeld.UmsatzAndere or UstFeld.ErwerbAndere or UstFeld.ReverseChargeEu or UstFeld.ReverseChargeSonstige => new(g.Key, grundlage, steuer),
            >= UstFeld.Vorsteuer => new(g.Key, null, steuer),
            _ => new(g.Key, grundlage, null),
        };
    })];

    public Geldbetrag Steuer => new(Zeilen.Where(z => z.Feld < UstFeld.Vorsteuer).Sum(z => z.Steuer?.Cent ?? 0));
    public Geldbetrag Vorsteuer => new(Zeilen.Where(z => z.Feld >= UstFeld.Vorsteuer).Sum(z => z.Steuer?.Cent ?? 0));

    /// <summary>Zu zahlen, negativ bei einer Erstattung.</summary>
    public Geldbetrag Zahllast => Steuer - Vorsteuer;

    public static Umsatzsteuer Berechnen(Steuerzeitraum zeitraum, IReadOnlyList<Buchung> buchungen, IReadOnlyList<Rechnungsumsatz> rechnungen, IEnumerable<Kategorie> kategorien, IReadOnlyList<Steuerstatus> status)
    {
        var kategorie = kategorien.ToDictionary(k => k.Id);
        var alle = new List<UstPosten>();
        var zahlungen = buchungen.Where(b => b is { RechnungId: not null, Datum: not null }).ToLookup(b => b.RechnungId!.Value);

        foreach (var r in rechnungen) NachRechnung(r, [.. zahlungen[r.Rechnung.Id]], status, alle);
        foreach (var b in buchungen.Where(b => b is { Art: Buchungsart.Einnahme, RechnungId: null, Datum: not null })) NachEinnahme(b, status, alle);
        foreach (var b in buchungen.Where(b => b.Art == Buchungsart.Ausgabe)) NachAusgabe(b, kategorie, status, alle);

        var posten = alle.Where(p => p.Tag >= zeitraum.Von && p.Tag <= zeitraum.Bis && (p.Grundlage.Cent != 0 || p.Steuer.Cent != 0)).OrderBy(p => p.Tag).ToList();
        var hinweise = new List<string>();
        if (posten.Any(p => p.Feld == UstFeld.Steuerfrei) && posten.Any(p => p.Feld >= UstFeld.Vorsteuer)) hinweise.Add("Du hast steuerfreie Umsätze. Vorsteuer aus Ausgaben für diese Umsätze ist nicht abziehbar (§ 15 Abs. 2 UStG). Das prüft OwnLedger nicht.");
        if (posten.Any(p => p.Feld is UstFeld.LieferungEu or UstFeld.LeistungEu)) hinweise.Add("Für Umsätze an Unternehmen in der EU ist zusätzlich eine Zusammenfassende Meldung nötig (§ 18a UStG).");
        if (Steuerstatus.Am(status, zeitraum.Bis) is { Besteuerung: Besteuerung.Kleinunternehmer } && posten.Any(p => p.Feld is >= UstFeld.Erwerb19 and <= UstFeld.ErwerbAndere or UstFeld.ReverseChargeEu or UstFeld.ReverseChargeSonstige))
            hinweise.Add("Auch als Kleinunternehmer schuldest du diese Steuer und musst sie anmelden (§ 18 Abs. 4a UStG).");
        return new(zeitraum, posten, hinweise);
    }

    private static UstFeld? Umsatzfeld(Steuerfall fall, decimal satz) => fall switch
    {
        Steuerfall.Steuerpflichtig => satz switch { 19 => UstFeld.Umsatz19, 7 => UstFeld.Umsatz7, 0 => UstFeld.Umsatz0, _ => UstFeld.UmsatzAndere },
        Steuerfall.LieferungEu => UstFeld.LieferungEu,
        Steuerfall.LeistungEu => UstFeld.LeistungEu,
        Steuerfall.Ausfuhr => UstFeld.Ausfuhr,
        Steuerfall.Steuerfrei => UstFeld.Steuerfrei,
        Steuerfall.EmpfaengerSchuldet => UstFeld.EmpfaengerSchuldet,
        Steuerfall.LeistungAusland => UstFeld.LeistungAusland,
        _ => null, // Kleinunternehmer melden ihre Umsätze nicht an, § 19 Abs. 1 Satz 2 UStG. Nicht Steuerbares gehört nicht hinein.
    };

    private static void NachRechnung(Rechnungsumsatz u, IReadOnlyList<Buchung> zahlungen, IReadOnlyList<Steuerstatus> status, List<UstPosten> alle)
    {
        var r = u.Rechnung;
        if (!r.Fest || r.IstStorno || Umsatzfeld(r.Steuerfall, 0) is null) return;
        var ausgefuehrt = r.LeistungEnde;
        void dazu(DateOnly tag, IEnumerable<Rechnungsanteil> anteile, int vorzeichen, string text, long? buchung = null)
        {
            foreach (var a in anteile) alle.Add(new(Umsatzfeld(r.Steuerfall, a.Satz)!.Value, tag, text, new(vorzeichen * (a.Brutto - a.Steuer).Cent), new(vorzeichen * a.Steuer.Cent), buchung, r.Id));
        }
        static IEnumerable<Rechnungsanteil> anteile(Buchung b) => b.Positionen.Select(p => new Rechnungsanteil(p.KategorieId, p.Satz, p.Betrag, p.Steuer));

        // Maßgeblich ist die Versteuerungsart zur Zeit der Leistung. So wird bei einem Wechsel nichts doppelt oder gar nicht erfasst (§ 20 Satz 3 UStG).
        var meldetNachRechnung = r.Steuerfall is Steuerfall.LieferungEu or Steuerfall.LeistungEu; // § 18b UStG, unabhängig von der Zahlung
        var nachZahlung = !meldetNachRechnung && Steuerstatus.Am(status, ausgefuehrt)?.Versteuerung != Versteuerungsart.Soll;
        if (nachZahlung || (!meldetNachRechnung && u.StorniertAm < ausgefuehrt))
        {
            foreach (var z in zahlungen) dazu(z.Datum!.Value, anteile(z), 1, z.Text, z.Id);
            return;
        }

        var tag = r.Steuerfall == Steuerfall.LieferungEu ? Spaetestens(r.Datum, ausgefuehrt) : ausgefuehrt;
        var rest = r.Anteile.ToList();
        if (!meldetNachRechnung)
        {
            // Anzahlungen vor der Leistung sind schon bei Zahlung zu versteuern, § 13 Abs. 1 Nr. 1 Buchst. a Satz 4 UStG.
            foreach (var z in zahlungen.Where(z => z.Datum < ausgefuehrt))
            {
                dazu(z.Datum!.Value, anteile(z), 1, z.Text, z.Id);
                rest.AddRange(anteile(z).Select(a => a with { Brutto = -a.Brutto, Steuer = -a.Steuer }));
            }
        }
        var zusammen = rest.GroupBy(a => a.Satz).Select(g => new Rechnungsanteil(null, g.Key, new(g.Sum(a => a.Brutto.Cent)), new(g.Sum(a => a.Steuer.Cent)))).ToList();
        dazu(tag, zusammen, 1, $"Rechnung {r.Nummer}");
        // Minderungen wirken in dem Zeitraum, in dem sie eintreten, § 17 Abs. 1 Satz 8 und Abs. 2 UStG.
        var ausgebucht = u.Ausgebucht.Cent == 0 ? [] : r.Aufteilen(u.Ausgebucht, []);
        if (u.AusgebuchtAm is { } a1) dazu(a1, ausgebucht, -1, $"Ausgebucht, Rechnung {r.Nummer}");
        if (u.StorniertAm is { } s)
        {
            dazu(s, r.Anteile, -1, $"Storno, Rechnung {r.Nummer}");
            dazu(s, ausgebucht, 1, $"Storno, Rechnung {r.Nummer}");
        }
    }

    private static void NachEinnahme(Buchung b, IReadOnlyList<Steuerstatus> status, List<UstPosten> alle)
    {
        var gezahlt = b.Datum!.Value;
        var ausgefuehrt = b.Leistungsdatum ?? gezahlt;
        var soll = Steuerstatus.Am(status, ausgefuehrt)?.Versteuerung == Versteuerungsart.Soll;
        foreach (var p in b.Positionen)
        {
            if (Umsatzfeld(p.Steuerfall, p.Satz) is not { } feld) continue;
            var tag = p.Steuerfall switch
            {
                Steuerfall.LieferungEu => Spaetestens(b.Belegdatum ?? gezahlt, ausgefuehrt),
                Steuerfall.LeistungEu => ausgefuehrt,
                _ => soll && ausgefuehrt < gezahlt ? ausgefuehrt : gezahlt,
            };
            alle.Add(new(feld, tag, b.Text, p.Netto, p.Steuer, b.Id, null));
        }
    }

    private static void NachAusgabe(Buchung b, Dictionary<long, Kategorie> kategorien, IReadOnlyList<Steuerstatus> status, List<UstPosten> alle)
    {
        foreach (var p in b.Positionen)
        {
            var tag = Entstehung(b, p);
            if (p.Steuerfall.SteuerZusaetzlich())
            {
                var feld = p.Steuerfall switch
                {
                    Steuerfall.ReverseChargeEu => UstFeld.ReverseChargeEu,
                    Steuerfall.ReverseChargeSonstige => UstFeld.ReverseChargeSonstige,
                    _ => p.Satz switch { 19 => UstFeld.Erwerb19, 7 => UstFeld.Erwerb7, _ => UstFeld.ErwerbAndere },
                };
                alle.Add(new(feld, tag, b.Text, p.Betrag, p.Steuer, b.Id, null));
            }
            if (AbziehbareVorsteuer(b, p, kategorien[p.KategorieId!.Value], status) is { Cent: not 0 } vorsteuer)
            {
                alle.Add(new(p.Steuerfall switch
                {
                    Steuerfall.ErwerbEu => UstFeld.VorsteuerErwerb,
                    Steuerfall.Einfuhrumsatzsteuer => UstFeld.VorsteuerEinfuhr,
                    Steuerfall.ReverseChargeEu or Steuerfall.ReverseChargeSonstige => UstFeld.VorsteuerReverseCharge,
                    _ => UstFeld.Vorsteuer,
                }, tag, b.Text, default, vorsteuer, b.Id, null));
            }
        }
    }

    /// <summary>Vorsteuer für den betrieblichen Teil, sofern Status und Kategorie den Abzug zulassen (§ 15, § 19 Abs. 1 UStG).</summary>
    public static Geldbetrag AbziehbareVorsteuer(Buchung b, Position p, Kategorie k, IReadOnlyList<Steuerstatus> status) =>
        k.Vorsteuer && p.Steuer.Cent != 0 && Steuerstatus.Am(status, Entstehung(b, p)) is { Besteuerung: Besteuerung.Regelbesteuerung } ? Eur.Betrieblich(p.Steuer, p) : default;

    /// <summary>Tag, an dem Steuer oder Vorsteuer aus einer Ausgabe entsteht.</summary>
    internal static DateOnly Entstehung(Buchung b, Position p)
    {
        var rechnung = b.Belegdatum ?? b.Datum!.Value;
        var ausgefuehrt = b.Leistungsdatum ?? rechnung;
        switch (p.Steuerfall)
        {
            case Steuerfall.ErwerbEu: // § 13 Abs. 1 Nr. 6 UStG
                return Spaetestens(rechnung, ausgefuehrt);
            case Steuerfall.ReverseChargeEu: // § 13b Abs. 1 und 4 UStG
                return b.Datum < ausgefuehrt ? b.Datum.Value : ausgefuehrt;
            case Steuerfall.ReverseChargeSonstige: // § 13b Abs. 2 und 4 UStG
                return b.Datum < ausgefuehrt ? b.Datum.Value : Spaetestens(rechnung, ausgefuehrt);
            case Steuerfall.Einfuhrumsatzsteuer:
                return rechnung;
            default: // § 15 Abs. 1 Nr. 1 UStG: Leistung und Rechnung müssen vorliegen, bei Anzahlungen Zahlung und Rechnung.
                var beides = rechnung > ausgefuehrt ? rechnung : ausgefuehrt;
                if (b.Datum is not { } gezahlt) return beides;
                var angezahlt = rechnung > gezahlt ? rechnung : gezahlt;
                return angezahlt < beides ? angezahlt : beides;
        }
    }

    /// <summary>Mit der Rechnung, spätestens am Ende des Monats nach der Leistung.</summary>
    private static DateOnly Spaetestens(DateOnly rechnung, DateOnly ausgefuehrt)
    {
        var ende = new DateOnly(ausgefuehrt.Year, ausgefuehrt.Month, 1).AddMonths(2).AddDays(-1);
        return rechnung < ende ? rechnung : ende;
    }
}
