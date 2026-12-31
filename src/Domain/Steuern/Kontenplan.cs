using OwnLedger.Domain.Buchen;
using OwnLedger.Domain.Stammdaten;

namespace OwnLedger.Domain.Steuern;

public enum Kontenrahmen { Skr03, Skr04 }

/// <summary>Zuordnung von Kategorien und Geldkonten zu den Sachkonten einer Steuerkanzlei. Ohne eigene Eingabe gilt die Vorgabe des Kontenrahmens.</summary>
/// <param name="Kategorien">Abweichende Konten je Kategorie.</param>
/// <param name="Geldkonten">Abweichende Konten je Geldkonto.</param>
public sealed record Kontenplan(Kontenrahmen Rahmen = Kontenrahmen.Skr03, string Berater = "", string Mandant = "",
    IReadOnlyDictionary<long, string>? Kategorien = null, IReadOnlyDictionary<long, string>? Geldkonten = null)
{
    private string Von(string skr03, string skr04) => Rahmen == Kontenrahmen.Skr03 ? skr03 : skr04;

    public string Privatentnahme => Von("1800", "2100");
    public string Privateinlage => Von("1890", "2180");
    public string Einfuhrumsatzsteuer => Von("1588", "1433");
    public string BewirtungNichtAbziehbar => Von("4654", "6644");
    public string Betriebsausstattung => Von("0400", "0630");

    public string Konto(Kategorie k, Steuerfall fall, decimal satz, int jahr) => Kategorien?.GetValueOrDefault(k.Id) ?? Vorgabe(k, fall, satz, jahr);

    public string Konto(Geldkonto konto, IEnumerable<Geldkonto> alle) => Geldkonten?.GetValueOrDefault(konto.Id) ?? Vorgabe(konto, alle);

    /// <summary>Leer, wenn der Kontenrahmen kein eindeutiges Konto kennt.</summary>
    public string Vorgabe(Kategorie k, Steuerfall fall, decimal satz, int jahr) => k.Richtung == Buchungsrichtung.Einnahme ? Erloes(k, fall, satz, jahr) : Aufwand(k);

    public string Vorgabe(Geldkonto konto, IEnumerable<Geldkonto> alle)
    {
        var kasse = konto.Art == Geldkontoart.Kasse;
        var platz = alle.Where(x => x.Art == Geldkontoart.Kasse == kasse).OrderBy(x => x.Id).TakeWhile(x => x.Id != konto.Id).Count();
        return platz > (kasse ? 2 : 5) ? "" : (int.Parse(kasse ? Von("1000", "1600") : Von("1200", "1800")) + 10 * platz).ToString();
    }

    private string Erloes(Kategorie k, Steuerfall fall, decimal satz, int jahr) => (fall, satz) switch
    {
        _ when k.Posten == EurPosten.UmsatzsteuerErstattung => Von("1780", "3820"),
        (Steuerfall.Steuerpflichtig, 19) => k.Posten switch
        {
            EurPosten.AnlagenVerkauf => Von("8820", "4845"),
            EurPosten.PrivateKfzNutzung => Von("8921", "4645"),
            EurPosten.SonstigeEntnahmen => Von("8910", "4620"),
            _ => Von("8400", "4400"),
        },
        (Steuerfall.Steuerpflichtig, 7) => k.Posten == EurPosten.SonstigeEntnahmen ? Von("8915", "4610") : Von("8300", "4300"),
        (Steuerfall.Steuerpflichtig, 0) => Von("8290", "4290"),
        // Der Kontenrahmen 2025 hat für Kleinunternehmer ein neues Konto bekommen.
        (Steuerfall.Kleinunternehmer, _) => jahr >= 2025 ? Von("8192", "4184") : Von("8195", "4185"),
        (Steuerfall.Steuerfrei, _) => Von("8100", "4100"),
        (Steuerfall.Ausfuhr, _) => Von("8120", "4120"),
        (Steuerfall.LieferungEu, _) => Von("8125", "4125"),
        (Steuerfall.LeistungEu, _) => Von("8336", "4336"),
        (Steuerfall.EmpfaengerSchuldet, _) => Von("8337", "4337"),
        (Steuerfall.LeistungAusland, _) => Von("8338", "4338"),
        _ => Von("8200", "4200"),
    };

    private string Aufwand(Kategorie k) => k.Posten switch
    {
        EurPosten.Waren => Von("3200", "5200"),
        EurPosten.Fremdleistungen => Von("3100", "5900"),
        EurPosten.Personal => Von("4120", "6020"),
        EurPosten.AfaImmateriell => Von("4822", "6200"),
        EurPosten.AfaBeweglich => Von("4830", "6220"),
        EurPosten.Gwg => Von("4855", "6260"),
        EurPosten.Sammelposten => Von("4862", "6264"),
        EurPosten.Restbuchwert => Von("2310", "6895"),
        EurPosten.Raummiete => Von("4210", "6310"),
        EurPosten.RaumSonstige => Von("4240", "6325"),
        EurPosten.Telekommunikation => Von("4920", "6805"),
        EurPosten.Reisekosten => Von("4670", "6670"),
        EurPosten.Fortbildung => Von("4945", "6821"),
        EurPosten.Beratung => Von("4950", "6825"),
        EurPosten.MieteBeweglich => Von("4960", "6835"),
        EurPosten.BeitraegeVersicherungen => Von("4380", "6420"),
        EurPosten.Edv => Von("4806", "6495"),
        EurPosten.Arbeitsmittel => Von("4930", "6815"),
        EurPosten.Werbung => Von("4600", "6600"),
        EurPosten.Instandhaltung => Von("4805", "6470"),
        EurPosten.VerpackungTransport => Von("4910", "6800"),
        EurPosten.Schuldzinsen => Von("2120", "7320"),
        EurPosten.UmsatzsteuerZahlung => Von("1780", "3820"),
        EurPosten.Uebrige => Von("4900", "6300"),
        EurPosten.Geschenke => k.AbzugProzent == 0 ? Von("4635", "6620") : Von("4630", "6610"),
        EurPosten.Bewirtung => Von("4650", "6640"),
        EurPosten.Verpflegung => Von("4674", "6674"),
        EurPosten.Arbeitszimmer => Von("4288", "6348"),
        EurPosten.Gewerbesteuer => Von("4320", "7610"),
        EurPosten.KfzLeasing => Von("4570", "6560"),
        EurPosten.KfzSteuerVersicherung => Von("4520", "6520"),
        EurPosten.KfzSonstige => Von("4530", "6530"),
        EurPosten.KfzFahrtenPrivatwagen => Von("4590", "6590"),
        EurPosten.Anlagekauf => Betriebsausstattung,
        _ => "",
    };

    /// <summary>Konten, die ihren Steuersatz schon enthalten. Ein Steuerschlüssel wäre dort doppelt.</summary>
    public bool RechnetSteuerSelbst(string konto) => int.TryParse(konto, out var n) && (Rahmen == Kontenrahmen.Skr03
        ? n is >= 8300 and <= 8310 or >= 8400 and <= 8410 or 8820 or 8910 or 8915 or 8921 or 3300 or 3400
        : n is >= 4300 and <= 4310 or >= 4400 and <= 4410 or 4845 or 4620 or 4610 or 4645 or 5300 or 5400);

    public IReadOnlyList<string> Pruefen()
    {
        var fehler = new List<string>();
        if (Berater.Length > 0 && !(int.TryParse(Berater, out var b) && b is >= 1001 and <= 9999999)) fehler.Add("Die Beraternummer hat vier bis sieben Ziffern und beginnt bei 1001.");
        if (Mandant.Length > 0 && !(int.TryParse(Mandant, out var m) && m is >= 1 and <= 99999)) fehler.Add("Die Mandantennummer liegt zwischen 1 und 99999.");
        foreach (var konto in (Kategorien?.Values ?? []).Concat(Geldkonten?.Values ?? []).Where(k => k.Length != 4 || !k.All(char.IsAsciiDigit)).Distinct()) fehler.Add($"Das Konto „{konto}“ muss genau vier Ziffern haben.");
        return fehler;
    }
}

/// <param name="Soll">Bezieht sich auf <paramref name="Konto"/>, das Gegenkonto steht auf der anderen Seite.</param>
/// <param name="Schluessel">Buchungsschlüssel für die Steuer, leer ohne Steuer und bei Konten, die sie selbst rechnen.</param>
public sealed record Stapelzeile(Geldbetrag Betrag, bool Soll, string Konto, string Gegenkonto, string Schluessel, Buchung Buchung);

/// <summary>Die Zahlungen eines Zeitraums als doppelte Buchführung. Grundlage für die Übergabe an eine Steuerkanzlei.</summary>
/// <param name="OhneKonto">Kategorien und Geldkonten, denen noch ein Konto fehlt.</param>
public sealed record Buchungsstapel(Steuerzeitraum Zeitraum, IReadOnlyList<Stapelzeile> Zeilen, IReadOnlyList<string> OhneKonto, IReadOnlyList<string> Hinweise)
{
    public static Buchungsstapel Berechnen(Steuerzeitraum zeitraum, Kontenplan plan, IEnumerable<Buchung> buchungen, IReadOnlyList<Kategorie> kategorien, IReadOnlyList<Geldkonto> geldkonten, IReadOnlyList<Steuerstatus> status)
    {
        var zeilen = new List<Stapelzeile>();
        var fehlend = new SortedSet<string>(StringComparer.CurrentCulture);
        var hinweise = new List<string>();
        var (satzUnbekannt, schluesselOffen, jahreswechsel, teilabzug) = (0, 0, 0, 0);
        var jeKategorie = kategorien.ToDictionary(k => k.Id);
        var jeGeldkonto = geldkonten.ToDictionary(k => k.Id);
        var alle = buchungen.ToList();

        string geld(long id)
        {
            var konto = plan.Konto(jeGeldkonto[id], geldkonten);
            if (konto.Length == 0) fehlend.Add(jeGeldkonto[id].Name);
            return konto;
        }

        foreach (var b in alle.Where(b => b.Datum >= zeitraum.Von && b.Datum <= zeitraum.Bis).OrderBy(b => b.Datum).ThenBy(b => b.Id))
        {
            void zeile(Geldbetrag betrag, bool soll, string konto, string gegen, string schluessel = "")
            {
                if (betrag.Cent == 0) return;
                zeilen.Add(betrag.Cent < 0 ? new(-betrag, !soll, konto, gegen, schluessel, b) : new(betrag, soll, konto, gegen, schluessel, b));
            }

            if (b.EurJahr is not null && b.EurJahr != b.Datum!.Value.Year) jahreswechsel++;
            switch (b.Art)
            {
                case Buchungsart.Privateinlage: zeile(b.Betrag, true, geld(b.GeldkontoId!.Value), plan.Privateinlage); continue;
                case Buchungsart.Privatentnahme: zeile(b.Betrag, false, geld(b.GeldkontoId!.Value), plan.Privatentnahme); continue;
                case Buchungsart.Umbuchung: zeile(b.Betrag, false, geld(b.GeldkontoId!.Value), geld(b.GegenkontoId!.Value)); continue;
            }

            var einnahme = b.Art == Buchungsart.Einnahme;
            foreach (var p in b.Positionen)
            {
                var k = jeKategorie[p.KategorieId!.Value];
                // Ohne Zahlung kommt der Wert aus dem Privaten oder geht dorthin, eine Abschreibung mindert die Anlage.
                var konto = b.GeldkontoId is { } g ? geld(g) : einnahme ? plan.Privatentnahme
                    : k.Posten is EurPosten.AfaBeweglich or EurPosten.AfaImmateriell or EurPosten.AfaUnbeweglich or EurPosten.Sammelposten ? plan.Betriebsausstattung : plan.Privateinlage;
                var gegen = plan.Konto(k, p.Steuerfall, p.Satz, b.Datum!.Value.Year);
                if (gegen.Length == 0) fehlend.Add(k.Name);

                if (einnahme)
                {
                    var schluessel = "";
                    if (p.Steuerfall == Steuerfall.Steuerpflichtig && p.Satz != 0)
                    {
                        if (p.Satz is not (19 or 7)) satzUnbekannt++;
                        else if (!plan.RechnetSteuerSelbst(gegen)) schluessel = p.Satz == 19 ? "3" : "2";
                    }
                    zeile(p.Betrag, true, konto, gegen, schluessel);
                    continue;
                }

                var betrieblich = Eur.Betrieblich(p.Betrag, p);
                var abziehbar = Umsatzsteuer.AbziehbareVorsteuer(b, p, k, status).Cent != 0;
                var bu = "";
                if (p.Steuerfall == Steuerfall.Einfuhrumsatzsteuer) gegen = abziehbar ? plan.Einfuhrumsatzsteuer : gegen;
                else if (p.Steuerfall == Steuerfall.Steuerpflichtig && abziehbar)
                {
                    if (p.Satz is not (19 or 7)) satzUnbekannt++;
                    else if (!plan.RechnetSteuerSelbst(gegen)) bu = p.Satz == 19 ? "9" : "8";
                }
                else if (p.Steuerfall.SteuerZusaetzlich())
                {
                    // Die Schlüssel buchen Steuer und Vorsteuer in gleicher Höhe, das stimmt nur beim vollen Abzug.
                    bu = (p.Steuerfall, p.Satz) switch { _ when !abziehbar || p.PrivatProzent != 0 => "", (Steuerfall.ErwerbEu, 19) => "19", (Steuerfall.ErwerbEu, 7) => "18", (not Steuerfall.ErwerbEu, 19) => "94", _ => "" };
                    if (bu.Length == 0) schluesselOffen++;
                }

                var abzug = betrieblich;
                if (k.Posten == EurPosten.Bewirtung && k.AbzugProzent < 100)
                {
                    abzug = Geldbetrag.AusEuro(betrieblich.Euro * k.AbzugProzent / 100m);
                    zeile(betrieblich - abzug, false, konto, plan.BewirtungNichtAbziehbar, bu);
                }
                else if (k.AbzugProzent is > 0 and < 100) teilabzug++;
                zeile(abzug, false, konto, gegen, bu);
                zeile(p.Betrag - betrieblich, false, konto, plan.Privatentnahme);
            }
        }

        if (satzUnbekannt > 0) hinweise.Add($"Bei {satzUnbekannt} Positionen ist der Steuersatz weder 19 % noch 7 %. Sie stehen ohne Steuerschlüssel im Stapel, die Kanzlei muss die Steuer ergänzen.");
        if (schluesselOffen > 0) hinweise.Add($"Bei {schluesselOffen} Positionen schuldest du die Steuer selbst, aber es gibt keinen passenden Schlüssel. Die Kanzlei muss die Steuer ergänzen.");
        if (teilabzug > 0) hinweise.Add($"{teilabzug} Positionen sind nur teilweise abziehbar und stehen ganz auf dem Konto ihrer Kategorie.");
        if (jahreswechsel > 0) hinweise.Add($"{jahreswechsel} Zahlungen zählen steuerlich zu einem anderen Jahr. Sie stehen hier am Tag der Zahlung.");
        if (alle.Count(b => b.Datum is null && b.Belegdatum <= zeitraum.Bis) is > 0 and var offen) hinweise.Add($"{offen} unbezahlte Ausgaben fehlen im Stapel, weil er nur Zahlungen enthält.");
        if (Steuerstatus.Am(status, zeitraum.Bis) is { Besteuerung: Besteuerung.Regelbesteuerung, Versteuerung: Versteuerungsart.Soll }) hinweise.Add("Du versteuerst nach Leistung (Soll). Der Stapel bucht die Umsatzsteuer erst bei der Zahlung. Gib der Kanzlei deine Rechnungen dazu.");
        return new(zeitraum, zeilen, [.. fehlend], hinweise);
    }
}
