using System.Globalization;
using OwnLedger.Domain;
using OwnLedger.Domain.Rechnungen;
using OwnLedger.Domain.Stammdaten;
using OwnLedger.Domain.Steuern;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace OwnLedger.Infrastructure.Rechnungen;

/// <summary>Zeichnet Rechnungen, Stornorechnungen und Angebote.</summary>
internal sealed class Rechnungsdruck : Briefbogen
{
    private readonly Rechnung _r;

    private Rechnungsdruck(Rechnung rechnung) : base(rechnung.Aussteller!) => _r = rechnung;

    /// <param name="xml">Eingebettete E-Rechnung, bei Entwürfen keine.</param>
    public static byte[] Erzeugen(Rechnung rechnung, byte[]? xml, DateTimeOffset zeit) =>
        Erzeugen(() => new Rechnungsdruck(rechnung), $"{Bezeichnung(rechnung)} {rechnung.Nummer}".Trim(), xml, zeit);

    private static string Bezeichnung(Rechnung r) => r.IstAngebot ? "Angebot" : r.IstStorno ? "Stornorechnung" : r.Fest ? "Rechnung" : "Entwurf";

    protected override void Zeichnen()
    {
        Briefkopf(_r.Empfaenger, Angaben(), $"{Bezeichnung(_r)} {_r.Nummer}".Trim());
        if (_r.StornoNummer is { } bezug) Absatz($"Hebt die Rechnung {bezug} vom {Datum(_r.StornoDatum!.Value)} vollständig auf.");
        Absatz(_r.Einleitung);
        _y += 6;

        Tabelle();
        Summen();
        if (_r.Pflichthinweis.Length > 0) Absatz(_r.Pflichthinweis);
        if (_r.GueltigBis is { } bis) Absatz($"An dieses Angebot halte ich mich bis zum {Datum(bis)} gebunden. Zahlbar innerhalb von {_r.Zahlungsziel} Tagen nach Rechnungsdatum.");
        else if (!_r.IstStorno) Absatz(Zahlungsweg($"Bitte überweisen Sie {Euro(_r.Brutto)} bis zum {Datum(_r.Faellig)}", $"Zahlbar bis zum {Datum(_r.Faellig)}.", _r.Nummer));
        Absatz(_r.Schlusstext);
    }

    private IEnumerable<(string, string)> Angaben()
    {
        if (_r.Nummer is { } nummer) yield return (_r.IstAngebot ? "Angebotsnummer" : "Rechnungsnummer", nummer);
        yield return (_r.IstAngebot ? "Datum" : "Rechnungsdatum", Datum(_r.Datum));
        if (_r.GueltigBis is { } gueltig) yield return ("Gültig bis", Datum(gueltig));
        else yield return _r.LeistungBis is { } bis && bis != _r.LeistungVon ? ("Leistungszeitraum", $"{Datum(_r.LeistungVon)} – {Datum(bis)}") : ("Leistungsdatum", Datum(_r.LeistungVon));
        if (!_r.IstStorno && !_r.IstAngebot) yield return ("Fällig am", Datum(_r.Faellig));
        var referenz = _r.Kaeuferreferenz.Length > 0 ? _r.Kaeuferreferenz : _r.Empfaenger?.Kaeuferreferenz ?? "";
        if (referenz.Length > 0) yield return ("Ihre Referenz", referenz);
        if (_r.Empfaenger?.UstId is { Length: > 0 } id) yield return ("Ihre USt-IdNr.", id);
    }

    private bool MitSteuer => _r.Steuerfall == Steuerfall.Steuerpflichtig;

    private void Tabelle()
    {
        Tabellenkopf();
        var nr = 0;
        foreach (var p in _r.Posten)
        {
            nr++;
            var text = p.Text.Trim().Split('\n').SelectMany((t, i) => Umbruch(t, i == 0 ? Fett : Normal, 80 * Mm).Select(z => (z, i == 0 ? Fett : Normal))).ToList();
            if (p.RabattProzent != 0) text.Add(($"abzüglich {p.RabattProzent.ToString("0.##", Deutsch)} % Rabatt ({Euro(-p.Rabatt)})", Normal));
            if (_y + Math.Min(text.Count, 4) * 12.5 + 8 > Unten) { Seite(); Tabellenkopf(); }
            var oben = _y;
            Text(nr.ToString(Deutsch), Normal, Grau, Links, _y);
            Rechtsbuendig($"{p.Menge.ToString("#,0.####", Deutsch).Replace('-', '\u2212')} {Name(p.Einheit)}".Trim(), Normal, Schwarz, 134 * Mm, _y);
            Rechtsbuendig(p.Einzelpreis.ToString("#,0.00##", Deutsch), Normal, Schwarz, 156 * Mm, _y);
            if (MitSteuer) Rechtsbuendig(p.Satz.ToString("0.##", Deutsch) + " %", Normal, Grau, 168 * Mm, _y);
            Rechtsbuendig(Zahl(p.Netto), Normal, Schwarz, Rechts, _y);
            foreach (var (zeile, schrift) in text)
            {
                if (_y > Unten) { Seite(); Tabellenkopf(); }
                Text(zeile, schrift, schrift == Fett ? Schwarz : Grau, Links + 9 * Mm, _y);
                _y += 12.5;
            }
            _y += 3;
            Strich(Linie, Links, _y - 6);
            _y += 6;
        }
    }

    private void Tabellenkopf()
    {
        Text("Pos.", Kopf, Grau, Links, _y);
        Text("Leistung", Kopf, Grau, Links + 9 * Mm, _y);
        Rechtsbuendig("Menge", Kopf, Grau, 134 * Mm, _y);
        Rechtsbuendig("Einzelpreis", Kopf, Grau, 156 * Mm, _y);
        if (MitSteuer) Rechtsbuendig("USt", Kopf, Grau, 168 * Mm, _y);
        Rechtsbuendig(MitSteuer ? "Netto €" : "Betrag €", Kopf, Grau, Rechts, _y);
        _y += 7;
        Strich(new XPen(XColor.FromArgb(15, 118, 110), 1.2), Links, _y);
        _y += 14;
    }

    private void Summen()
    {
        var zeilen = new List<(string, string)>();
        if (MitSteuer)
        {
            zeilen.Add(("Summe netto", Euro(_r.Netto)));
            zeilen.AddRange(_r.Gruppen.Select(g => ($"Umsatzsteuer {g.Satz.ToString("0.##", Deutsch)} %" + (_r.Gruppen.Count > 1 ? $" auf {Euro(g.Netto)}" : ""), Euro(g.Steuer))));
        }
        if (_y + zeilen.Count * 14 + 40 > Unten) Seite();
        _y += 4;
        foreach (var (name, wert) in zeilen)
        {
            Text(name, Normal, Grau, 110 * Mm, _y);
            Rechtsbuendig(wert, Normal, Schwarz, Rechts, _y);
            _y += 14;
        }
        Strich(Linie, 110 * Mm, _y - 6);
        _y += 8;
        Text(_r.IstStorno ? "Stornobetrag" : "Gesamtbetrag", Summe, Schwarz, 110 * Mm, _y);
        Rechtsbuendig(Euro(_r.Brutto), Summe, Schwarz, Rechts, _y);
        _y += 28;
    }

    internal static string Name(Einheit e) => e switch
    {
        Einheit.Stueck => "Stück", Einheit.Stunde => "Std.", Einheit.Tag => "Tage", Einheit.Woche => "Wochen", Einheit.Monat => "Monate", Einheit.Pauschal => "pauschal",
        Einheit.Kilometer => "km", Einheit.Kilogramm => "kg", Einheit.Meter => "m", Einheit.Quadratmeter => "m²", Einheit.Kubikmeter => "m³", _ => "l",
    };
}
