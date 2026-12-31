using OwnLedger.Domain.Stammdaten;
using OwnLedger.Domain.Steuern;

namespace OwnLedger.Domain.Rechnungen;

public enum Einheit { Stueck, Stunde, Tag, Woche, Monat, Pauschal, Kilometer, Kilogramm, Meter, Quadratmeter, Kubikmeter, Liter }

/// <summary>Zeile einer Rechnung. Der Preis ist netto, gerundet wird einmal je Zeile auf ganze Cent.</summary>
public sealed record Rechnungsposten(string Text, decimal Menge, Einheit Einheit, decimal Einzelpreis, decimal Satz, long? KategorieId, decimal RabattProzent = 0)
{
    public Geldbetrag Grundbetrag => Geldbetrag.AusEuro(Menge * Einzelpreis);
    public Geldbetrag Rabatt => Geldbetrag.AusEuro(Grundbetrag.Euro * RabattProzent / 100m);
    public Geldbetrag Netto => Grundbetrag - Rabatt;
}

/// <summary>Entgelt und Steuer für einen Steuersatz, § 14 Abs. 4 Nr. 7 und 8 UStG.</summary>
public sealed record Steuergruppe(decimal Satz, Geldbetrag Netto, Geldbetrag Steuer);

/// <summary>Teil des Rechnungsbetrags, der auf eine Kategorie und einen Steuersatz entfällt.</summary>
public sealed record Rechnungsanteil(long? KategorieId, decimal Satz, Geldbetrag Brutto, Geldbetrag Steuer);

/// <param name="Aussteller">Stand beim Festschreiben. Spätere Änderungen der Stammdaten wirken nicht auf alte Rechnungen.</param>
/// <param name="GueltigBis">Nur bei Angeboten. Sie haben denselben Aufbau wie Rechnungen, aber eine Bindefrist statt einer Leistungszeit.</param>
/// <param name="Steuerhinweis">Eigener Hinweis bei steuerfreien Umsätzen, zum Beispiel die genaue Vorschrift.</param>
public sealed record Rechnung(
    long Id, DateOnly Datum, DateOnly LeistungVon, DateOnly? LeistungBis, int Zahlungsziel, Steuerfall Steuerfall, IReadOnlyList<Rechnungsposten> Posten,
    long? KundeId = null, string Einleitung = "", string Schlusstext = "", string Kaeuferreferenz = "", string Steuerhinweis = "", long? BereichId = null,
    string? Nummer = null, bool Fest = false, Unternehmen? Aussteller = null, Kontakt? Empfaenger = null,
    long? StornoVon = null, string? StornoNummer = null, DateOnly? StornoDatum = null, DateOnly? GueltigBis = null)
{
    public bool IstAngebot => GueltigBis is not null;
    public bool IstStorno => StornoVon is not null;
    public DateOnly Faellig => Datum.AddDays(Zahlungsziel);
    public DateOnly LeistungEnde => LeistungBis ?? LeistungVon;

    /// <summary>Die Steuer wird je Steuersatz aus der Summe berechnet, nicht je Zeile.</summary>
    public IReadOnlyList<Steuergruppe> Gruppen => [.. Posten.GroupBy(p => Steuerfall == Steuerfall.Steuerpflichtig ? p.Satz : 0).OrderByDescending(g => g.Key).Select(g =>
    {
        var netto = new Geldbetrag(g.Sum(p => p.Netto.Cent));
        return new Steuergruppe(g.Key, netto, Steuerrechnung.Aufschlag(netto, g.Key));
    })];

    public Geldbetrag Netto => new(Posten.Sum(p => p.Netto.Cent));
    public Geldbetrag Steuer => new(Gruppen.Sum(g => g.Steuer.Cent));
    public Geldbetrag Brutto => Netto + Steuer;

    /// <summary>Hinweis, der wegen des Steuerfalls auf der Rechnung stehen muss (§ 14 Abs. 4 Nr. 8, § 14a UStG, § 34a UStDV).</summary>
    public string Pflichthinweis => Steuerfall switch
    {
        Steuerfall.Kleinunternehmer => "Steuerbefreiung für Kleinunternehmer nach § 19 UStG. Es wird keine Umsatzsteuer berechnet.",
        Steuerfall.Steuerfrei => Steuerhinweis.Trim(),
        Steuerfall.Ausfuhr => "Steuerfreie Ausfuhrlieferung, § 4 Nr. 1 Buchst. a UStG.",
        Steuerfall.LieferungEu => "Steuerfreie innergemeinschaftliche Lieferung, § 4 Nr. 1 Buchst. b UStG.",
        Steuerfall.LeistungEu or Steuerfall.EmpfaengerSchuldet => "Steuerschuldnerschaft des Leistungsempfängers",
        Steuerfall.LeistungAusland or Steuerfall.Ohne => Steuerhinweis.Trim().Length > 0 ? Steuerhinweis.Trim() : "Nicht im Inland steuerbare Leistung.",
        _ => "",
    };

    /// <summary>Verteilt Brutto und Steuer centgenau auf Kategorien und Steuersätze.</summary>
    public IReadOnlyList<Rechnungsanteil> Anteile
    {
        get
        {
            var anteile = new List<Rechnungsanteil>();
            foreach (var gruppe in Gruppen)
            {
                Geldbetrag netto = default, steuer = default;
                foreach (var teil in Posten.Where(p => Steuerfall != Steuerfall.Steuerpflichtig || p.Satz == gruppe.Satz).GroupBy(p => p.KategorieId))
                {
                    var summe = new Geldbetrag(teil.Sum(p => p.Netto.Cent));
                    netto += summe;
                    // Laufende Summe runden, damit die Teile zusammen genau die Gruppensteuer ergeben.
                    var bis = gruppe.Netto.Cent == 0 ? default : Geldbetrag.AusEuro(gruppe.Steuer.Euro * netto.Cent / gruppe.Netto.Cent);
                    anteile.Add(new(teil.Key, gruppe.Satz, summe + bis - steuer, bis - steuer));
                    steuer = bis;
                }
            }
            return anteile;
        }
    }

    /// <summary>Teilt eine Zahlung so auf, dass alle Teilzahlungen zusammen genau die Anteile der Rechnung ergeben.</summary>
    /// <param name="bisher">Schon gebuchte Zahlungen, je Kategorie und Satz zusammengefasst.</param>
    public IReadOnlyList<Rechnungsanteil> Aufteilen(Geldbetrag zahlung, IReadOnlyList<Rechnungsanteil> bisher)
    {
        if (Brutto.Cent == 0) throw new InvalidOperationException("Eine Rechnung über null Euro hat keine Zahlung.");
        var stand = bisher.Sum(b => b.Brutto.Cent) + zahlung.Cent;
        var teile = new List<Rechnungsanteil>();
        long ziel = 0, vorher = 0;
        foreach (var a in Anteile)
        {
            ziel += a.Brutto.Cent;
            var bis = Geldbetrag.AusEuro((decimal)ziel * stand / Brutto.Cent / 100m).Cent;
            var anteil = bis - vorher;
            vorher = bis;
            var steuer = a.Brutto.Cent == 0 ? 0 : Geldbetrag.AusEuro((decimal)a.Steuer.Cent * anteil / a.Brutto.Cent / 100m).Cent;
            var alt = bisher.Where(b => b.KategorieId == a.KategorieId && b.Satz == a.Satz).ToList();
            var neu = new Rechnungsanteil(a.KategorieId, a.Satz, new(anteil - alt.Sum(b => b.Brutto.Cent)), new(steuer - alt.Sum(b => b.Steuer.Cent)));
            if (neu.Brutto.Cent != 0 || neu.Steuer.Cent != 0) teile.Add(neu);
        }
        return teile;
    }

    /// <summary>Stornorechnung mit umgekehrten Mengen. Sie bekommt eine eigene Nummer.</summary>
    public Rechnung Storno(DateOnly tag) => this with
    {
        Id = 0, Datum = tag, Zahlungsziel = 0, Nummer = null, Fest = false, StornoVon = Id, StornoNummer = Nummer, StornoDatum = Datum,
        Einleitung = "", Schlusstext = "", Posten = [.. Posten.Select(p => p with { Menge = -p.Menge })],
    };

    /// <summary>Was vor dem Festschreiben fehlt: Pflichtangaben nach § 14 Abs. 4, § 14a UStG und § 34a UStDV.</summary>
    public IReadOnlyList<string> Pruefen(Unternehmen aussteller, Kontakt? empfaenger)
    {
        var fehler = new List<string>();
        void wenn(bool falsch, string text) { if (falsch) fehler.Add(text); }
        static bool leer(string t) => string.IsNullOrWhiteSpace(t);
        wenn(leer(aussteller.Name) || leer(aussteller.Strasse) || leer(aussteller.Plz) || leer(aussteller.Ort), "In den Stammdaten fehlen Name oder Anschrift deines Unternehmens.");
        wenn(!IstAngebot && leer(aussteller.Steuernummer) && leer(aussteller.UstId), "In den Stammdaten fehlt deine Steuernummer oder USt-IdNr.");
        wenn(empfaenger is null, "Bitte wähle einen Kunden.");
        if (empfaenger is { } k)
        {
            wenn(leer(k.Strasse) || leer(k.Plz) || leer(k.Ort), $"Bei „{k.Name}“ fehlt die Anschrift.");
            wenn(Steuerfall is Steuerfall.LieferungEu or Steuerfall.LeistungEu or Steuerfall.EmpfaengerSchuldet && leer(k.UstId), $"Bei „{k.Name}“ fehlt die USt-IdNr. Dieser Steuerfall braucht sie.");
            wenn(Steuerfall is Steuerfall.LieferungEu or Steuerfall.LeistungEu && k.Land == "DE", "Der Kunde sitzt in Deutschland, der Steuerfall gilt nur für andere EU-Länder.");
        }
        wenn(Steuerfall is Steuerfall.LieferungEu or Steuerfall.LeistungEu && leer(aussteller.UstId), "Für Umsätze in andere EU-Länder brauchst du eine eigene USt-IdNr. in den Stammdaten.");
        wenn(!Steuerfall.ErlaubtBeiEinnahme(), "Der Steuerfall passt nicht zu einer Einnahme.");
        wenn(Steuerfall == Steuerfall.Steuerfrei && leer(Steuerhinweis), "Bitte gib an, nach welcher Vorschrift der Umsatz steuerfrei ist, zum Beispiel „Steuerfrei nach § 4 Nr. 21 UStG“.");
        wenn(Posten.Count == 0, "Es gibt noch keine Posten.");
        wenn(Posten.Any(p => leer(p.Text)), "Jeder Posten braucht eine Beschreibung.");
        wenn(Posten.Any(p => p.Menge == 0), "Jeder Posten braucht eine Menge.");
        wenn(Posten.Any(p => p.Einzelpreis < 0), "Ein Einzelpreis darf nicht negativ sein. Für einen Abzug gib eine negative Menge ein.");
        wenn(Posten.Any(p => p.Einzelpreis != decimal.Round(p.Einzelpreis, 4) || p.Menge != decimal.Round(p.Menge, 4)), "Mengen und Preise dürfen höchstens vier Nachkommastellen haben.");
        wenn(Posten.Any(p => p.RabattProzent is < 0 or > 100), "Der Rabatt liegt zwischen 0 und 100 Prozent.");
        wenn(Posten.Any(p => p.Satz is < 0 or > 100), "Der Steuersatz ist ungültig.");
        wenn(Posten.Any(p => p.KategorieId is null), "Jeder Posten braucht eine Kategorie.");
        wenn(!IstStorno && Posten.Count > 0 && Brutto.Cent <= 0, "Der Gesamtbetrag muss größer als null sein.");
        wenn(LeistungBis < LeistungVon, "Das Ende der Leistung liegt vor dem Beginn.");
        wenn(GueltigBis < Datum, "Das Angebot wäre schon vor seinem Datum abgelaufen.");
        wenn(Zahlungsziel is < 0 or > 365, "Das Zahlungsziel liegt zwischen 0 und 365 Tagen.");
        return fehler;
    }
}

public enum Angebotsstatus { Entwurf, Offen, Abgelaufen, Angenommen, Abgelehnt }

public enum Rechnungsstatus { Entwurf, Offen, Ueberfaellig, Teilbezahlt, Bezahlt, Storniert, Ausgebucht }
