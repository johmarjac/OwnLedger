using OwnLedger.Domain.Buchen;
using OwnLedger.Domain.Stammdaten;

namespace OwnLedger.Domain.Steuern;

public enum EurGruppe { Einnahmen, Ausgaben, BeschraenktAbziehbar }

/// <summary>Zeile der Einnahmenüberschussrechnung, unabhängig vom Formular eines Jahres.</summary>
public sealed record EurFeld(string Schluessel, string Name, EurGruppe Gruppe);

public sealed record EurZeile(EurFeld Feld, Geldbetrag Betrag, Geldbetrag NichtAbziehbar);

/// <summary>Beitrag einer Buchung zu einer Zeile.</summary>
public sealed record EurPostenherkunft(EurFeld Feld, long BuchungId, DateOnly Tag, string Text, Geldbetrag Betrag, Geldbetrag NichtAbziehbar);

public sealed record Eur(int Jahr, IReadOnlyList<EurPostenherkunft> Posten, IReadOnlyList<string> Hinweise)
{
    public const string Kleinunternehmer = "Kleinunternehmer", Steuerpflichtig = "Steuerpflichtig", Steuerfrei = "Steuerfrei", Umsatzsteuer = "Umsatzsteuer", Vorsteuer = "Vorsteuer";

    public static readonly IReadOnlyList<EurFeld> Felder =
    [
        new(Kleinunternehmer, "Betriebseinnahmen als Kleinunternehmer", EurGruppe.Einnahmen),
        new(Steuerpflichtig, "Umsatzsteuerpflichtige Betriebseinnahmen", EurGruppe.Einnahmen),
        new(Steuerfrei, "Umsatzsteuerfreie und nicht steuerbare Betriebseinnahmen, Empfänger schuldet die Steuer", EurGruppe.Einnahmen),
        new(Umsatzsteuer, "Vereinnahmte Umsatzsteuer", EurGruppe.Einnahmen),
        new(nameof(EurPosten.UmsatzsteuerErstattung), "Vom Finanzamt erstattete Umsatzsteuer", EurGruppe.Einnahmen),
        new(nameof(EurPosten.AnlagenVerkauf), "Veräußerung oder Entnahme von Anlagevermögen", EurGruppe.Einnahmen),
        new(nameof(EurPosten.PrivateKfzNutzung), "Private Kfz-Nutzung", EurGruppe.Einnahmen),
        new(nameof(EurPosten.SonstigeEntnahmen), "Sonstige Sach-, Nutzungs- und Leistungsentnahmen", EurGruppe.Einnahmen),
        new(nameof(EurPosten.Waren), "Waren, Roh- und Hilfsstoffe", EurGruppe.Ausgaben),
        new(nameof(EurPosten.Fremdleistungen), "Bezogene Fremdleistungen", EurGruppe.Ausgaben),
        new(nameof(EurPosten.Personal), "Personal", EurGruppe.Ausgaben),
        new(nameof(EurPosten.AfaUnbeweglich), "Abschreibung unbeweglicher Wirtschaftsgüter", EurGruppe.Ausgaben),
        new(nameof(EurPosten.AfaImmateriell), "Abschreibung immaterieller Wirtschaftsgüter", EurGruppe.Ausgaben),
        new(nameof(EurPosten.AfaBeweglich), "Abschreibung beweglicher Wirtschaftsgüter", EurGruppe.Ausgaben),
        new(nameof(EurPosten.Gwg), "Geringwertige Wirtschaftsgüter", EurGruppe.Ausgaben),
        new(nameof(EurPosten.Sammelposten), "Auflösung von Sammelposten", EurGruppe.Ausgaben),
        new(nameof(EurPosten.Restbuchwert), "Restbuchwert ausgeschiedener Anlagegüter", EurGruppe.Ausgaben),
        new(nameof(EurPosten.Raummiete), "Miete für Geschäftsräume", EurGruppe.Ausgaben),
        new(nameof(EurPosten.RaumSonstige), "Sonstige Aufwendungen für betriebliche Räume", EurGruppe.Ausgaben),
        new(nameof(EurPosten.Telekommunikation), "Telekommunikation", EurGruppe.Ausgaben),
        new(nameof(EurPosten.Reisekosten), "Übernachtungs- und Reisenebenkosten", EurGruppe.Ausgaben),
        new(nameof(EurPosten.Fortbildung), "Fortbildung", EurGruppe.Ausgaben),
        new(nameof(EurPosten.Beratung), "Rechts- und Steuerberatung, Buchführung", EurGruppe.Ausgaben),
        new(nameof(EurPosten.MieteBeweglich), "Miete und Leasing beweglicher Güter (ohne Kfz)", EurGruppe.Ausgaben),
        new(nameof(EurPosten.BeitraegeVersicherungen), "Beiträge, Gebühren, Versicherungen (ohne Kfz)", EurGruppe.Ausgaben),
        new(nameof(EurPosten.Edv), "Laufende EDV-Kosten", EurGruppe.Ausgaben),
        new(nameof(EurPosten.Arbeitsmittel), "Arbeitsmittel", EurGruppe.Ausgaben),
        new(nameof(EurPosten.Instandhaltung), "Erhaltungsaufwand", EurGruppe.Ausgaben),
        new(nameof(EurPosten.VerpackungTransport), "Verpackung und Transport", EurGruppe.Ausgaben),
        new(nameof(EurPosten.Werbung), "Werbung", EurGruppe.Ausgaben),
        new(nameof(EurPosten.Schuldzinsen), "Schuldzinsen", EurGruppe.Ausgaben),
        new(Vorsteuer, "Gezahlte Vorsteuer", EurGruppe.Ausgaben),
        new(nameof(EurPosten.UmsatzsteuerZahlung), "An das Finanzamt gezahlte Umsatzsteuer", EurGruppe.Ausgaben),
        new(nameof(EurPosten.Uebrige), "Übrige Betriebsausgaben", EurGruppe.Ausgaben),
        new(nameof(EurPosten.KfzLeasing), "Kfz-Leasing", EurGruppe.Ausgaben),
        new(nameof(EurPosten.KfzSteuerVersicherung), "Kfz-Steuer, -Versicherung, Maut", EurGruppe.Ausgaben),
        new(nameof(EurPosten.KfzSonstige), "Sonstige Kfz-Kosten", EurGruppe.Ausgaben),
        new(nameof(EurPosten.KfzFahrtenPrivatwagen), "Betriebliche Fahrten mit dem Privatwagen", EurGruppe.Ausgaben),
        new(nameof(EurPosten.Geschenke), "Geschenke", EurGruppe.BeschraenktAbziehbar),
        new(nameof(EurPosten.Bewirtung), "Bewirtung", EurGruppe.BeschraenktAbziehbar),
        new(nameof(EurPosten.Verpflegung), "Verpflegungsmehraufwand", EurGruppe.BeschraenktAbziehbar),
        new(nameof(EurPosten.Arbeitszimmer), "Häusliches Arbeitszimmer", EurGruppe.BeschraenktAbziehbar),
        new(nameof(EurPosten.NichtAbziehbar), "Sonstige beschränkt abziehbare Ausgaben", EurGruppe.BeschraenktAbziehbar),
        new(nameof(EurPosten.Gewerbesteuer), "Gewerbesteuer", EurGruppe.BeschraenktAbziehbar),
    ];

    private static readonly Dictionary<string, EurFeld> Nach = Felder.ToDictionary(f => f.Schluessel);

    public IReadOnlyList<EurZeile> Zeilen =>
        [.. Felder.Select(f => (f, Teile: Posten.Where(p => p.Feld == f).ToList())).Where(z => z.Teile.Count > 0)
            .Select(z => new EurZeile(z.f, new(z.Teile.Sum(p => p.Betrag.Cent)), new(z.Teile.Sum(p => p.NichtAbziehbar.Cent))))];

    public Geldbetrag Einnahmen => new(Posten.Where(p => p.Feld.Gruppe == EurGruppe.Einnahmen).Sum(p => p.Betrag.Cent));
    public Geldbetrag Ausgaben => new(Posten.Where(p => p.Feld.Gruppe != EurGruppe.Einnahmen).Sum(p => p.Betrag.Cent));
    public Geldbetrag Gewinn => Einnahmen - Ausgaben;

    /// <summary>Gewinnermittlung nach § 4 Abs. 3 EStG: Es zählt der Tag der Zahlung (§ 11 EStG), mit der Ausnahme für wiederkehrende Zahlungen.</summary>
    public static Eur Berechnen(int jahr, IEnumerable<Buchung> buchungen, IEnumerable<Kategorie> kategorien, IReadOnlyList<Steuerstatus> status)
    {
        var kategorie = kategorien.ToDictionary(k => k.Id);
        var posten = new List<EurPostenherkunft>();
        var hinweise = new List<string>();
        bool gwg = false, jahreswechsel = false, anlagen = false, ohneStatus = false;

        foreach (var b in buchungen.Where(b => b.IstBetrieblich && b.Datum is { } d && (b.EurJahr ?? d.Year) == jahr))
        {
            void dazu(string schluessel, Geldbetrag betrag, Geldbetrag nicht = default)
            {
                if (betrag.Cent != 0 || nicht.Cent != 0) posten.Add(new(Nach[schluessel], b.Id, b.Datum!.Value, b.Text, betrag, nicht));
            }

            ohneStatus |= Steuerstatus.Am(status, b.Datum!.Value) is null;
            foreach (var p in b.Positionen)
            {
                var k = kategorie[p.KategorieId!.Value];
                if (b.Art == Buchungsart.Einnahme)
                {
                    dazu(k.Posten != EurPosten.Betriebseinnahmen ? k.Posten.ToString() : p.Steuerfall switch
                    {
                        Steuerfall.Kleinunternehmer => Kleinunternehmer,
                        Steuerfall.Steuerpflichtig => Steuerpflichtig,
                        _ => Steuerfrei,
                    }, p.Netto);
                    if (p.Steuerfall == Steuerfall.Steuerpflichtig) dazu(Umsatzsteuer, p.Steuer);
                }
                else
                {
                    var betrag = Betrieblich(p.Betrag, p);
                    // Bei § 13b UStG und beim innergemeinschaftlichen Erwerb wurde keine Steuer gezahlt, also gibt es hier auch keine Vorsteuer.
                    var vorsteuer = p.Steuerfall.SteuerZusaetzlich() ? default : Steuern.Umsatzsteuer.AbziehbareVorsteuer(b, p, k, status);
                    dazu(Vorsteuer, vorsteuer);
                    var kosten = betrag - vorsteuer;
                    var abziehbar = Geldbetrag.AusEuro(kosten.Euro * k.AbzugProzent / 100m);
                    dazu(k.Posten.ToString(), abziehbar, kosten - abziehbar);
                    gwg |= k.Posten == EurPosten.Gwg && p.Netto.Euro > 800;
                }
                anlagen |= k.Posten == EurPosten.AnlagenVerkauf;
                jahreswechsel |= b.EurJahr is null && k.Posten is EurPosten.UmsatzsteuerZahlung or EurPosten.UmsatzsteuerErstattung && b.Datum is { Month: 1, Day: <= 10 } or { Month: 12, Day: >= 22 };
            }
        }

        if (ohneStatus) hinweise.Add("Für einen Teil des Jahres ist kein Steuerstatus eingetragen. Vorsteuer wird dort als Betriebsausgabe mitgerechnet.");
        if (jahreswechsel) hinweise.Add("Eine Umsatzsteuerzahlung liegt höchstens zehn Tage neben dem Jahreswechsel. War sie auch in diesen zehn Tagen fällig, gehört sie zu dem Jahr, für das sie gezahlt wurde (§ 11 EStG). Du kannst das Steuerjahr in der Buchung ändern.");
        if (gwg) hinweise.Add("Eine Buchung unter „Geringwertige Wirtschaftsgüter“ liegt über 800 € netto. Darüber muss abgeschrieben werden (§ 6 Abs. 2 EStG).");
        if (anlagen) hinweise.Add("Beim Verkauf von Anlagegütern gehört auch der Restbuchwert in die EÜR. Er fehlt hier noch.");
        hinweise.Add("Abschreibungen berechnet OwnLedger noch nicht. Trage sie als Ausgabe ohne Geldkonto ein, sonst ist der Gewinn zu hoch.");
        return new(jahr, posten, hinweise);
    }

    /// <summary>Teil eines Betrags, der nicht auf private Nutzung entfällt.</summary>
    internal static Geldbetrag Betrieblich(Geldbetrag betrag, Position p) => p.PrivatProzent == 0 ? betrag : Geldbetrag.AusEuro(betrag.Euro * (100 - p.PrivatProzent) / 100m);
}
