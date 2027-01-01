using System.Globalization;
using Avalonia.Data.Converters;
using OwnLedger.Application.Buchen;
using OwnLedger.Domain;
using OwnLedger.Domain.Buchen;
using OwnLedger.Domain.Rechnungen;
using OwnLedger.Domain.Stammdaten;
using OwnLedger.Domain.Steuern;

namespace OwnLedger.Presentation.Grundlage;

public sealed record Auswahl<T>(T Wert, string Name)
{
    public override string ToString() => Name;
}

/// <summary>Deutsche Schreibweise für Beträge und Daten, in beide Richtungen.</summary>
public static class Anzeige
{
    public static readonly CultureInfo Deutsch = CultureInfo.GetCultureInfo("de-DE");

    public static readonly IValueConverter Betrag = new FuncValueConverter<Geldbetrag, string>(Euro);
    public static readonly IValueConverter Tag = new FuncValueConverter<DateOnly?, string>(d => d is { } t ? Datum(t) : "");

    public static readonly IValueConverter Buchung = new FuncValueConverter<Buchungszeile?, string>(b => b is null ? "" : Vorlesen(b.Text, Datum(b.Tag), b.Kategorie, b.Konto, Euro(b.Wirkung),
        b.Bezahlt ? "" : "offen", b.IstStorno ? "Storno" : "", b.Storniert ? "storniert" : "", b.Belege > 0 ? "mit Beleg" : "", b.Fest ? "festgeschrieben" : ""));

    public static string Euro(Geldbetrag b) => b.Euro.ToString("N2", Deutsch).Replace("-", "\u2212") + " €";
    public static string Datum(DateOnly d) => d.ToString("dd.MM.yyyy", Deutsch);
    public static string Eingabe(Geldbetrag b) => b.Euro.ToString("0.00", Deutsch);
    public static string Prozent(decimal satz) => satz.ToString("0.##", Deutsch);

    /// <summary>
    /// Liest einen Betrag. Punkte sind nur als Tausendertrenner mit genau drei Folgeziffern erlaubt,
    /// sonst würde aus „12.50“ still 1250 €.
    /// </summary>
    public static Geldbetrag? BetragLesen(string? text)
    {
        var t = (text ?? "").Replace("€", "").Replace("\u2212", "-").Replace(" ", "").Replace("\u00A0", "");
        if (t.Contains('.') && !t.Contains(',') && t.Length - t.LastIndexOf('.') - 1 != 3) t = t.Count(c => c == '.') == 1 ? t.Replace('.', ',') : "?";
        var ganz = t.Split(',')[0].TrimStart('-').Split('.');
        if (ganz.Skip(1).Any(g => g.Length != 3) || (ganz.Length > 1 && ganz[0].Length is 0 or > 3)) return null;
        return decimal.TryParse(t, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands, Deutsch, out var wert)
            && Math.Abs(wert) < 1_000_000_000m && decimal.Round(wert, 2) == wert ? Geldbetrag.AusEuro(wert) : null;
    }

    /// <summary>Fasst eine Listenzeile für die Vorlesefunktion zusammen. Leeres fällt weg.</summary>
    public static string Vorlesen(params string[] teile) => string.Join(", ", teile.Where(t => t.Length > 0));

    public static decimal? ZahlLesen(string? text) =>
        decimal.TryParse((text ?? "").Replace("%", "").Trim().Replace('.', ','), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, Deutsch, out var wert) ? wert : null;

    public static DateTime? AlsZeit(DateOnly? tag) => tag?.ToDateTime(TimeOnly.MinValue);
    public static DateOnly? AlsTag(DateTime? zeit) => zeit is { } z ? DateOnly.FromDateTime(z) : null;

    public static string Name(this Buchungsart art) => art switch
    {
        Buchungsart.Privateinlage => "Privateinlage",
        Buchungsart.Privatentnahme => "Privatentnahme",
        _ => art.ToString(),
    };

    public static string Name(this Rhythmus r) => r switch
    {
        Rhythmus.Vierteljaehrlich => "Vierteljährlich",
        Rhythmus.Halbjaehrlich => "Halbjährlich",
        Rhythmus.Jaehrlich => "Jährlich",
        _ => "Monatlich",
    };

    public static string Name(this Steuerfall fall, bool einnahme) => fall switch
    {
        Steuerfall.Steuerpflichtig => einnahme ? "Mit Umsatzsteuer" : "Mit ausgewiesener Umsatzsteuer",
        Steuerfall.Ohne => einnahme ? "Ohne Umsatzsteuer (nicht steuerbar)" : "Ohne ausgewiesene Umsatzsteuer",
        Steuerfall.Kleinunternehmer => "Kleinunternehmer, § 19 UStG",
        Steuerfall.Steuerfrei => "Steuerfrei, § 4 UStG",
        Steuerfall.Ausfuhr => "Ausfuhr außerhalb der EU",
        Steuerfall.LieferungEu => "Warenlieferung an Unternehmen in der EU",
        Steuerfall.LeistungEu => "Dienstleistung an Unternehmen in der EU",
        Steuerfall.EmpfaengerSchuldet => "Empfänger schuldet die Steuer, § 13b UStG",
        Steuerfall.LeistungAusland => "Übrige Leistung im Ausland",
        Steuerfall.ErwerbEu => "Wareneinkauf aus der EU",
        Steuerfall.ReverseChargeEu => "Dienstleistung aus der EU, § 13b UStG",
        Steuerfall.ReverseChargeSonstige => "Andere Leistung nach § 13b UStG",
        Steuerfall.Einfuhrumsatzsteuer => "Einfuhrumsatzsteuer",
        _ => fall.ToString(),
    };

    public static string Name(this EurPosten p) => p switch
    {
        EurPosten.AnlagenVerkauf => "Verkauf von Anlagegütern",
        EurPosten.PrivateKfzNutzung => "Private Kfz-Nutzung",
        EurPosten.SonstigeEntnahmen => "Sonstige Entnahmen",
        EurPosten.UmsatzsteuerErstattung => "Umsatzsteuer-Erstattung",
        EurPosten.Waren => "Waren und Material",
        EurPosten.AfaUnbeweglich => "Abschreibung Gebäude",
        EurPosten.AfaImmateriell => "Abschreibung immaterieller Güter",
        EurPosten.AfaBeweglich => "Abschreibung beweglicher Güter",
        EurPosten.Gwg => "Geringwertige Wirtschaftsgüter",
        EurPosten.Raummiete => "Miete für Geschäftsräume",
        EurPosten.RaumSonstige => "Übrige Raumkosten",
        EurPosten.Beratung => "Rechts- und Steuerberatung",
        EurPosten.MieteBeweglich => "Miete und Leasing beweglicher Güter",
        EurPosten.BeitraegeVersicherungen => "Beiträge, Gebühren, Versicherungen",
        EurPosten.Edv => "Laufende EDV-Kosten",
        EurPosten.VerpackungTransport => "Verpackung und Transport",
        EurPosten.UmsatzsteuerZahlung => "Umsatzsteuer-Zahlung",
        EurPosten.Uebrige => "Übrige Betriebsausgaben",
        EurPosten.Verpflegung => "Verpflegungsmehraufwand",
        EurPosten.Arbeitszimmer => "Häusliches Arbeitszimmer",
        EurPosten.NichtAbziehbar => "Nicht abziehbar",
        EurPosten.KfzLeasing => "Kfz-Leasing",
        EurPosten.KfzSteuerVersicherung => "Kfz-Steuer, Versicherung, Maut",
        EurPosten.KfzSonstige => "Übrige Kfz-Kosten",
        EurPosten.Anlagekauf => "Anschaffung von Anlagegütern (wird abgeschrieben)",
        EurPosten.KfzFahrtenPrivatwagen => "Fahrten mit dem Privatwagen",
        _ => p.ToString(),
    };

    public static string Name(this Rechnungsstatus s) => s switch { Rechnungsstatus.Ueberfaellig => "Überfällig", Rechnungsstatus.Teilbezahlt => "Teilbezahlt", _ => s.ToString() };

    public static string Name(this Angebotsstatus s) => s.ToString();

    public static string Name(this Einheit e) => e switch
    {
        Einheit.Stueck => "Stück", Einheit.Kilometer => "Kilometer", Einheit.Quadratmeter => "Quadratmeter", _ => e.ToString(),
    };

    public static string Name(this Anlagenart a) => a switch { Anlagenart.Beweglich => "Beweglich (Geräte, Möbel, Fahrzeuge)", Anlagenart.Immateriell => "Immateriell (Software, Rechte)", _ => "Unbeweglich (Gebäude, Grundstücke)" };
    public static string Name(this Abschreibungsart a) => a switch
    {
        Abschreibungsart.Linear => "Linear, gleiche Jahresbeträge",
        Abschreibungsart.Degressiv => "Degressiv, fallende Jahresbeträge",
        Abschreibungsart.Sammelposten => "Sammelposten, fünf Jahre",
        Abschreibungsart.Sofort => "Sofort (Computer und Software)",
        _ => "Keine (z. B. Grund und Boden)",
    };

    public static string Name(this Geldkontoart art) => art switch { Geldkontoart.Bank => "Bankkonto", Geldkontoart.Zahlungsdienst => "Zahlungsdienst (z. B. PayPal)", _ => art.ToString() };
    public static string Name(this Besteuerung b) => b == Besteuerung.Kleinunternehmer ? "Kleinunternehmer (§ 19 UStG)" : "Regelbesteuerung";
    public static string Name(this Versteuerungsart v) => v == Versteuerungsart.Ist ? "Nach vereinnahmten Entgelten (Ist)" : "Nach vereinbarten Entgelten (Soll)";
    public static string Name(this Voranmeldung v) => v switch { Voranmeldung.Vierteljaehrlich => "Vierteljährlich", Voranmeldung.Keine => "Keine Voranmeldung", _ => "Monatlich" };
}
