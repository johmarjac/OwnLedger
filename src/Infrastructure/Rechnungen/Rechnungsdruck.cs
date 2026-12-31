using System.Globalization;
using OwnLedger.Domain;
using OwnLedger.Domain.Rechnungen;
using OwnLedger.Domain.Stammdaten;
using OwnLedger.Domain.Steuern;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace OwnLedger.Infrastructure.Rechnungen;

/// <summary>Zeichnet Rechnungen auf A4, mit dem Adressfeld an der Stelle für Fensterumschläge (DIN 5008, Form B).</summary>
internal sealed class Rechnungsdruck
{
    private const double Links = 25 * Mm, Rechts = 190 * Mm, Mm = 72 / 25.4, Unten = 262 * Mm;
    private static readonly CultureInfo Deutsch = CultureInfo.GetCultureInfo("de-DE");
    private static readonly XBrush Schwarz = new XSolidBrush(XColor.FromArgb(24, 28, 27)), Grau = new XSolidBrush(XColor.FromArgb(95, 105, 102)), Akzent = new XSolidBrush(XColor.FromArgb(15, 118, 110));
    private static readonly XPen Linie = new(XColor.FromArgb(200, 208, 205), 0.6);
    private static readonly XFont Normal = Schrift(9.5), Fett = Schrift(9.5, true), Klein = Schrift(7.5), Titel = Schrift(17, true), Kopf = Schrift(8, true), Summe = Schrift(11, true);

    private readonly PdfDocument _pdf = new();
    private readonly Rechnung _r;
    private XGraphics _g;
    private double _y;

    static Rechnungsdruck() => GlobalFontSettings.FontResolver ??= new Schriften();

    private Rechnungsdruck(Rechnung rechnung)
    {
        _r = rechnung;
        _g = Seite();
    }

    /// <param name="xml">Eingebettete E-Rechnung, bei Entwürfen keine.</param>
    public static byte[] Erzeugen(Rechnung rechnung, byte[]? xml, DateTimeOffset zeit)
    {
        // PDFsharp hält Schriften in gemeinsamen Zwischenspeichern.
        lock (Linie)
        {
            var druck = new Rechnungsdruck(rechnung);
            druck.Zeichnen();
            druck._pdf.Info.Title = $"{druck.Art} {rechnung.Nummer}".Trim();
            druck._pdf.Info.Author = rechnung.Aussteller!.Name;
            druck._pdf.Info.Creator = "OwnLedger";
            return PdfA3.Speichern(druck._pdf, xml, zeit);
        }
    }

    private string Art => _r.IstStorno ? "Stornorechnung" : _r.Fest ? "Rechnung" : "Entwurf";

    private static XFont Schrift(double groesse, bool fett = false)
    {
        GlobalFontSettings.FontResolver ??= new Schriften();
        return new("Inter", groesse, fett ? XFontStyleEx.Bold : XFontStyleEx.Regular, new XPdfFontOptions(PdfFontEncoding.Unicode, PdfFontEmbedding.TryComputeSubset));
    }

    private XGraphics Seite()
    {
        _g?.Dispose();
        var seite = _pdf.AddPage();
        (seite.Width, seite.Height) = (XUnit.FromMillimeter(210), XUnit.FromMillimeter(297));
        _y = 20 * Mm;
        return _g = XGraphics.FromPdfPage(seite);
    }

    private void Zeichnen()
    {
        var (a, k) = (_r.Aussteller!, _r.Empfaenger);
        Rechtsbuendig(a.Name, Schrift(13, true), Akzent, Rechts, 24 * Mm);
        var y = 29 * Mm;
        foreach (var zeile in new[] { a.Inhaber != a.Name ? a.Inhaber : "", a.Strasse, $"{a.Plz} {a.Ort}".Trim(), a.Telefon, a.Email }.Where(t => t.Length > 0))
        {
            Rechtsbuendig(zeile, Klein, Grau, Rechts, y);
            y += 10;
        }

        Text(Kuerzen($"{a.Name}, {a.Strasse}, {a.Plz} {a.Ort}", Schrift(6.5), 80 * Mm), Schrift(6.5), Grau, Links, 50 * Mm);
        y = 57 * Mm;
        foreach (var zeile in k is null ? ["Kein Kunde gewählt"] : Umbruch(k.Name, Normal, 80 * Mm).Concat([k.Zusatz, k.Strasse, $"{k.Plz} {k.Ort}".Trim(), Land(k.Land)]).Where(t => t.Length > 0))
        {
            Text(zeile, Normal, Schwarz, Links, y);
            y += 13;
        }

        y = 57 * Mm;
        foreach (var (name, wert) in Angaben())
        {
            Text(name, Klein, Grau, 125 * Mm, y);
            foreach (var zeile in Umbruch(wert, Normal, 33 * Mm))
            {
                Rechtsbuendig(zeile, Normal, Schwarz, Rechts, y);
                y += 13;
            }
        }

        _y = Math.Max(98 * Mm, y + 8 * Mm);
        Text($"{Art} {_r.Nummer}".Trim(), Titel, Schwarz, Links, _y);
        _y += 22;
        if (_r.StornoNummer is { } bezug) Absatz($"Hebt die Rechnung {bezug} vom {Datum(_r.StornoDatum!.Value)} vollständig auf.");
        Absatz(_r.Einleitung);
        _y += 6;

        Tabelle();
        Summen();
        if (_r.Pflichthinweis.Length > 0) Absatz(_r.Pflichthinweis);
        if (_r.IstStorno) { }
        else if (a.Iban.Length > 0)
            Absatz($"Bitte überweisen Sie {Euro(_r.Brutto)} bis zum {Datum(_r.Faellig)} auf das Konto {Pruefziffern.IbanLesbar(a.Iban)}" + (a.Bank.Length > 0 ? $" bei {a.Bank}" : "") + (_r.Nummer is { } n ? $". Verwendungszweck: {n}" : "."));
        else Absatz($"Zahlbar bis zum {Datum(_r.Faellig)}.");
        Absatz(_r.Schlusstext);
        _g.Dispose();
        Fusszeilen();
    }

    private IEnumerable<(string, string)> Angaben()
    {
        if (_r.Nummer is { } nummer) yield return ("Rechnungsnummer", nummer);
        yield return ("Rechnungsdatum", Datum(_r.Datum));
        yield return _r.LeistungBis is { } bis && bis != _r.LeistungVon ? ("Leistungszeitraum", $"{Datum(_r.LeistungVon)} – {Datum(bis)}") : ("Leistungsdatum", Datum(_r.LeistungVon));
        if (!_r.IstStorno) yield return ("Fällig am", Datum(_r.Faellig));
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
            _g.DrawLine(Linie, Links, _y - 6, Rechts, _y - 6);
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
        _g.DrawLine(new XPen(XColor.FromArgb(15, 118, 110), 1.2), Links, _y, Rechts, _y);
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
        _g.DrawLine(Linie, 110 * Mm, _y - 6, Rechts, _y - 6);
        _y += 8;
        Text(_r.IstStorno ? "Stornobetrag" : "Gesamtbetrag", Summe, Schwarz, 110 * Mm, _y);
        Rechtsbuendig(Euro(_r.Brutto), Summe, Schwarz, Rechts, _y);
        _y += 28;
    }

    private void Absatz(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        foreach (var zeile in text.Trim().Split('\n').SelectMany(t => t.Trim().Length == 0 ? [""] : Umbruch(t, Normal, Rechts - Links)))
        {
            if (_y > Unten) Seite();
            Text(zeile, Normal, Schwarz, Links, _y);
            _y += 13;
        }
        _y += 7;
    }

    private void Fusszeilen()
    {
        var a = _r.Aussteller!;
        var teile = new[]
        {
            string.Join(", ", new[] { a.Name, a.Strasse, $"{a.Plz} {a.Ort}".Trim() }.Where(t => t.Length > 0)),
            string.Join("   ", new[] { a.Steuernummer.Length > 0 ? "Steuernummer " + a.Steuernummer : "", a.UstId.Length > 0 ? "USt-IdNr. " + a.UstId : "" }.Where(t => t.Length > 0)),
            string.Join("   ", new[] { a.Iban.Length > 0 ? "IBAN " + Pruefziffern.IbanLesbar(a.Iban) : "", a.Bic.Length > 0 ? "BIC " + a.Bic : "", a.Bank }.Where(t => t.Length > 0)),
        }.Where(t => t.Length > 0).ToList();
        for (var i = 0; i < _pdf.PageCount; i++)
        {
            using var g = _g = XGraphics.FromPdfPage(_pdf.Pages[i]);
            g.DrawLine(Linie, Links, 272 * Mm, Rechts, 272 * Mm);
            var y = 277 * Mm;
            foreach (var teil in teile)
            {
                Text(Kuerzen(teil, Klein, Rechts - Links - 25 * Mm), Klein, Grau, Links, y);
                y += 10;
            }
            Rechtsbuendig($"Seite {i + 1} von {_pdf.PageCount}", Klein, Grau, Rechts, 277 * Mm);
        }
    }

    private void Text(string text, XFont schrift, XBrush farbe, double x, double y) => _g.DrawString(text, schrift, farbe, x, y);
    private void Rechtsbuendig(string text, XFont schrift, XBrush farbe, double x, double y) => _g.DrawString(text, schrift, farbe, x - _g.MeasureString(text, schrift).Width, y);

    private string Kuerzen(string text, XFont schrift, double breite)
    {
        while (text.Length > 1 && _g.MeasureString(text, schrift).Width > breite) text = text[..^2] + "…";
        return text;
    }

    private List<string> Umbruch(string text, XFont schrift, double breite)
    {
        var zeilen = new List<string>();
        var zeile = "";
        foreach (var wort in text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var rest = wort;
            if (zeile.Length > 0 && Breite(zeile + " " + rest) > breite) { zeilen.Add(zeile); zeile = ""; }
            // Ein einzelnes überlanges Wort wird hart getrennt, statt über den Rand zu laufen.
            while (zeile.Length == 0 && Breite(rest) > breite)
            {
                var n = rest.Length - 1;
                while (n > 1 && Breite(rest[..n]) > breite) n--;
                zeilen.Add(rest[..n]);
                rest = rest[n..];
            }
            zeile = zeile.Length == 0 ? rest : zeile + " " + rest;
        }
        if (zeile.Length > 0) zeilen.Add(zeile);
        return zeilen;
        double Breite(string t) => _g.MeasureString(t, schrift).Width;
    }

    private static string Zahl(Geldbetrag b) => b.Euro.ToString("N2", Deutsch).Replace('-', '\u2212');
    private static string Euro(Geldbetrag b) => Zahl(b) + " €";
    private static string Datum(DateOnly d) => d.ToString("dd.MM.yyyy", Deutsch);

    private static string Land(string kuerzel)
    {
        if (kuerzel is "" or "DE") return "";
        try { return new RegionInfo(kuerzel).EnglishName.ToUpperInvariant(); }
        catch (ArgumentException) { return kuerzel; }
    }

    internal static string Name(Einheit e) => e switch
    {
        Einheit.Stueck => "Stück", Einheit.Stunde => "Std.", Einheit.Tag => "Tage", Einheit.Woche => "Wochen", Einheit.Monat => "Monate", Einheit.Pauschal => "pauschal",
        Einheit.Kilometer => "km", Einheit.Kilogramm => "kg", Einheit.Meter => "m", Einheit.Quadratmeter => "m²", Einheit.Kubikmeter => "m³", _ => "l",
    };

    private sealed class Schriften : IFontResolver
    {
        public byte[] GetFont(string faceName) => PdfA3.Ressource(faceName);
        public FontResolverInfo ResolveTypeface(string familyName, bool isBold, bool isItalic) => new(isBold ? "Inter-SemiBold.ttf" : "Inter-Regular.ttf");
    }
}
