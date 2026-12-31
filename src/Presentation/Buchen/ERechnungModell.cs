using OwnLedger.Application.Rechnungen;
using OwnLedger.Presentation.Grundlage;

namespace OwnLedger.Presentation.Buchen;

public sealed record ERechnungszeile(string Text, string Menge, string Betrag);

/// <summary>Lesbare Darstellung einer empfangenen E-Rechnung. Maßgeblich ist das XML, nicht das Bild im PDF.</summary>
public sealed class ERechnungModell(ERechnung e)
{
    private readonly IReadOnlyList<string> _fehler = e.Pruefen();

    public ERechnung Rechnung => e;
    public string Titel => $"{(e.IstGutschrift ? "Gutschrift" : "Rechnung")} {e.Nummer}";
    public string Format => e.Format;
    public string Aussteller => string.Join("\n", new[] { e.Verkaeufer.Name, e.Verkaeufer.Strasse, $"{e.Verkaeufer.Plz} {e.Verkaeufer.Ort}".Trim(), e.Verkaeufer.UstId.Length > 0 ? "USt-IdNr. " + e.Verkaeufer.UstId : e.Verkaeufer.Steuernummer.Length > 0 ? "Steuernummer " + e.Verkaeufer.Steuernummer : "" }.Where(t => t.Length > 0));

    public string Angaben => string.Join("\n", new[]
    {
        e.Datum is { } d ? "Datum: " + Anzeige.Datum(d) : "",
        e.LeistungVon is { } von ? "Leistung: " + Anzeige.Datum(von) + (e.LeistungBis is { } bis && bis != von ? " bis " + Anzeige.Datum(bis) : "") : "",
        e.Faellig is { } f ? "Fällig: " + Anzeige.Datum(f) : "",
        e.Zahlungsbedingung,
        e.Iban.Length > 0 ? "IBAN: " + Domain.Stammdaten.Pruefziffern.IbanLesbar(e.Iban) : "",
        e.Kaeufer.Name.Length > 0 ? "An: " + e.Kaeufer.Name : "",
    }.Where(t => t.Length > 0));

    public IReadOnlyList<ERechnungszeile> Posten => [.. e.Posten.Select(p => new ERechnungszeile(p.Text, $"{p.Menge.ToString("0.####", Anzeige.Deutsch)} × {Geld(p.Preis)}", Geld(p.Netto)))];

    public IReadOnlyList<ERechnungszeile> Summen =>
    [
        .. e.Abzuege != 0 ? [new ERechnungszeile("Abzüge", "", Geld(-e.Abzuege))] : Array.Empty<ERechnungszeile>(),
        .. e.Zuschlaege != 0 ? [new ERechnungszeile("Zuschläge", "", Geld(e.Zuschlaege))] : Array.Empty<ERechnungszeile>(),
        new("Netto", "", Geld(e.Netto)),
        .. e.Steuern.Select(s => new ERechnungszeile($"Umsatzsteuer {(s.Satz ?? 0).ToString("0.##", Anzeige.Deutsch)} %" + (s.Grund.Length > 0 ? "\n" + s.Grund : ""), "", Geld(s.Steuer))),
        new("Gesamt", "", Geld(e.Brutto)),
        .. e.Zahlbetrag != e.Brutto ? [new ERechnungszeile("Zu zahlen", "", Geld(e.Zahlbetrag))] : Array.Empty<ERechnungszeile>(),
    ];

    public string Hinweise => string.Join("\n", e.Hinweise);
    public bool HatFehler => _fehler.Count > 0;
    public string Pruefung => HatFehler ? "Auffällig:\n" + string.Join("\n", _fehler.Select(f => "• " + f)) : "Pflichtangaben vorhanden, Beträge rechnerisch richtig.";

    private string Geld(decimal b) => b.ToString("N2", Anzeige.Deutsch).Replace("-", "\u2212") + " " + (e.Waehrung is "EUR" or "" ? "€" : e.Waehrung);
}
