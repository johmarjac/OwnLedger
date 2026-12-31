using System.Globalization;
using OwnLedger.Domain;
using OwnLedger.Domain.Rechnungen;
using OwnLedger.Domain.Stammdaten;
using OwnLedger.Domain.Steuern;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace OwnLedger.Infrastructure.Rechnungen;

/// <summary>Geschäftsbrief auf A4, mit dem Adressfeld an der Stelle für Fensterumschläge (DIN 5008, Form B).</summary>
internal abstract class Briefbogen
{
    protected const double Links = 25 * Mm, Rechts = 190 * Mm, Mm = 72 / 25.4, Unten = 262 * Mm;
    protected static readonly CultureInfo Deutsch = CultureInfo.GetCultureInfo("de-DE");
    protected static readonly XBrush Schwarz = new XSolidBrush(XColor.FromArgb(24, 28, 27)), Grau = new XSolidBrush(XColor.FromArgb(95, 105, 102)), Akzent = new XSolidBrush(XColor.FromArgb(15, 118, 110));
    protected static readonly XPen Linie = new(XColor.FromArgb(200, 208, 205), 0.6);
    protected static readonly XFont Normal = Schrift(9.5), Fett = Schrift(9.5, true), Klein = Schrift(7.5), Titel = Schrift(17, true), Kopf = Schrift(8, true), Summe = Schrift(11, true);

    // PDFsharp hält Schriften in gemeinsamen Zwischenspeichern.
    private static readonly Lock Sperre = new();

    private readonly PdfDocument _pdf = new();
    private readonly Unternehmen _aussteller;
    private XGraphics _g;
    protected double _y;

    static Briefbogen() => GlobalFontSettings.FontResolver ??= new Schriften();

    protected Briefbogen(Unternehmen aussteller)
    {
        _aussteller = aussteller;
        _g = Seite();
    }

    /// <param name="xml">Eingebettete E-Rechnung, sonst keine.</param>
    protected static byte[] Erzeugen(Func<Briefbogen> neu, string titel, byte[]? xml, DateTimeOffset zeit)
    {
        lock (Sperre)
        {
            var brief = neu();
            brief.Zeichnen();
            brief._g.Dispose();
            brief.Fusszeilen();
            (brief._pdf.Info.Title, brief._pdf.Info.Author, brief._pdf.Info.Creator) = (titel, brief._aussteller.Name, "OwnLedger");
            return PdfA3.Speichern(brief._pdf, xml, zeit);
        }
    }

    protected abstract void Zeichnen();

    protected static XFont Schrift(double groesse, bool fett = false)
    {
        GlobalFontSettings.FontResolver ??= new Schriften();
        return new("Inter", groesse, fett ? XFontStyleEx.Bold : XFontStyleEx.Regular, new XPdfFontOptions(PdfFontEncoding.Unicode, PdfFontEmbedding.TryComputeSubset));
    }

    protected XGraphics Seite()
    {
        _g?.Dispose();
        var seite = _pdf.AddPage();
        (seite.Width, seite.Height) = (XUnit.FromMillimeter(210), XUnit.FromMillimeter(297));
        _y = 20 * Mm;
        return _g = XGraphics.FromPdfPage(seite);
    }

    protected string Inhaber => _aussteller.Inhaber.Length > 0 ? _aussteller.Inhaber : _aussteller.Name;

    /// <summary>Bitte um Überweisung mit den eigenen Bankdaten, ohne IBAN nur der kurze Satz.</summary>
    protected string Zahlungsweg(string bitte, string ohneKonto, string? zweck) => _aussteller.Iban.Length == 0 ? ohneKonto :
        $"{bitte} auf das Konto {Pruefziffern.IbanLesbar(_aussteller.Iban)}" + (_aussteller.Bank.Length > 0 ? $" bei {_aussteller.Bank}" : "") + (zweck is { } z ? $". Verwendungszweck: {z}" : ".");

    protected void Strich(XPen stift, double von, double y) => _g.DrawLine(stift, von, y, Rechts, y);

    /// <summary>Absender, Anschrift, Angaben rechts daneben und die Überschrift.</summary>
    protected void Briefkopf(Kontakt? empfaenger, IEnumerable<(string, string)> angaben, string ueberschrift)
    {
        var (a, k) = (_aussteller, empfaenger);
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
        foreach (var (name, wert) in angaben)
        {
            Text(name, Klein, Grau, 125 * Mm, y);
            foreach (var zeile in Umbruch(wert, Normal, 33 * Mm))
            {
                Rechtsbuendig(zeile, Normal, Schwarz, Rechts, y);
                y += 13;
            }
        }

        _y = Math.Max(98 * Mm, y + 8 * Mm);
        Text(ueberschrift, Titel, Schwarz, Links, _y);
        _y += 22;
    }

    protected void Absatz(string text)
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

    protected void Fusszeilen()
    {
        var a = _aussteller;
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

    protected void Text(string text, XFont schrift, XBrush farbe, double x, double y) => _g.DrawString(text, schrift, farbe, x, y);
    protected void Rechtsbuendig(string text, XFont schrift, XBrush farbe, double x, double y) => _g.DrawString(text, schrift, farbe, x - _g.MeasureString(text, schrift).Width, y);

    protected string Kuerzen(string text, XFont schrift, double breite)
    {
        while (text.Length > 1 && _g.MeasureString(text, schrift).Width > breite) text = text[..^2] + "…";
        return text;
    }

    protected List<string> Umbruch(string text, XFont schrift, double breite)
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

    protected static string Zahl(Geldbetrag b) => b.Euro.ToString("N2", Deutsch).Replace('-', '\u2212');
    protected static string Euro(Geldbetrag b) => Zahl(b) + " €";
    protected static string Datum(DateOnly d) => d.ToString("dd.MM.yyyy", Deutsch);

    protected static string Land(string kuerzel)
    {
        if (kuerzel is "" or "DE") return "";
        try { return new RegionInfo(kuerzel).EnglishName.ToUpperInvariant(); }
        catch (ArgumentException) { return kuerzel; }
    }

    private sealed class Schriften : IFontResolver
    {
        public byte[] GetFont(string faceName) => PdfA3.Ressource(faceName);
        public FontResolverInfo ResolveTypeface(string familyName, bool isBold, bool isItalic) => new(isBold ? "Inter-SemiBold.ttf" : "Inter-Regular.ttf");
    }
}
