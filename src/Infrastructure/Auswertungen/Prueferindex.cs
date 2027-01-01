using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using OwnLedger.Domain.Stammdaten;

namespace OwnLedger.Infrastructure.Auswertungen;

/// <param name="Typen">Datentypen der Spalten, wie sie in der Datenbank deklariert sind.</param>
/// <param name="Schluessel">Spalten des Primärschlüssels in ihrer Reihenfolge.</param>
internal sealed record Exporttabelle(string Name, string[] Spalten, string[] Typen, string[] Schluessel, IReadOnlyList<(string Spalte, string Ziel)> Verweise, List<object?[]> Zeilen);

/// <summary>Beschreibung der Tabellen nach dem Beschreibungsstandard für die Datenträgerüberlassung (index.xml), damit Prüfprogramme sie einlesen können.</summary>
internal static partial class Prueferindex
{
    public const string Dtd = "gdpdu-01-09-2004.dtd";

    [GeneratedRegex(@"^\d{4}-\d\d-\d\d$")] private static partial Regex Tag { get; }

    public static byte[] Schreiben(IEnumerable<Exporttabelle> tabellen, Unternehmen unternehmen, string stand)
    {
        using var speicher = new MemoryStream();
        using (var x = XmlWriter.Create(speicher, new() { Indent = true, Encoding = new UTF8Encoding(false) }))
        {
            x.WriteStartDocument();
            x.WriteDocType("DataSet", null, Dtd, null);
            x.WriteStartElement("DataSet");
            x.WriteElementString("Version", "1.0");
            x.WriteStartElement("DataSupplier");
            x.WriteElementString("Name", unternehmen.Name);
            x.WriteElementString("Location", $"{unternehmen.Plz} {unternehmen.Ort}".Trim());
            x.WriteElementString("Comment", $"Export aus OwnLedger, Stand {stand}");
            x.WriteEndElement();
            x.WriteStartElement("Media");
            x.WriteElementString("Name", "OwnLedger");
            foreach (var t in tabellen) Tabelle(x, t);
            x.WriteEndDocument();
        }
        return speicher.ToArray();
    }

    private static void Tabelle(XmlWriter x, Exporttabelle t)
    {
        x.WriteStartElement("Table");
        x.WriteElementString("URL", $"daten/{t.Name}.csv");
        x.WriteElementString("Name", t.Name);
        x.WriteElementString("Description", Beschreibung(t.Name));
        Leer(x, "UTF8");
        x.WriteElementString("DecimalSymbol", ",");
        x.WriteElementString("DigitGroupingSymbol", ".");
        // Die erste Zeile enthält die Spaltennamen.
        x.WriteStartElement("Range");
        x.WriteElementString("From", "2");
        x.WriteEndElement();
        x.WriteStartElement("VariableLength");
        x.WriteElementString("ColumnDelimiter", ";");
        x.WriteStartElement("RecordDelimiter");
        x.WriteCharEntity('\r');
        x.WriteCharEntity('\n');
        x.WriteEndElement();
        x.WriteElementString("TextEncapsulator", "\"");

        // Der Standard verlangt Schlüsselspalten am Zeilenanfang.
        var schluessel = t.Spalten.Take(t.Schluessel.Length).SequenceEqual(t.Schluessel) ? t.Schluessel.Length : 0;
        for (var i = 0; i < t.Spalten.Length; i++)
        {
            x.WriteStartElement(i < schluessel ? "VariablePrimaryKey" : "VariableColumn");
            x.WriteElementString("Name", t.Spalten[i]);
            var werte = t.Zeilen.Select(z => z[i]).Where(w => w is not null).ToList();
            if (t.Typen[i] == "INTEGER")
            {
                x.WriteStartElement("Numeric");
                // Cent-Beträge erscheinen dem Prüfer als Euro.
                if (t.Spalten[i].EndsWith("_cent", StringComparison.Ordinal)) x.WriteElementString("ImpliedAccuracy", "2");
                x.WriteEndElement();
            }
            else if (werte.Count > 0 && werte.All(w => w is string s && Tag.IsMatch(s)))
            {
                x.WriteStartElement("Date");
                x.WriteElementString("Format", "YYYY-MM-DD");
                x.WriteEndElement();
            }
            else Leer(x, "AlphaNumeric");
            x.WriteEndElement();
        }
        foreach (var (spalte, ziel) in t.Verweise)
        {
            x.WriteStartElement("ForeignKey");
            x.WriteElementString("Name", spalte);
            x.WriteElementString("References", ziel);
            x.WriteEndElement();
        }
        x.WriteEndElement();
        x.WriteEndElement();
    }

    private static void Leer(XmlWriter x, string name) { x.WriteStartElement(name); x.WriteEndElement(); }

    private static string Beschreibung(string tabelle) => tabelle switch
    {
        "buchung" => "Zahlungen, Einnahmen, Ausgaben, private Vorgänge und Umbuchungen",
        "position" => "Aufteilung der Buchungen auf Kategorien und Steuer, Beträge brutto",
        "kategorie" => "Einnahme- und Ausgabearten mit ihrer steuerlichen Einordnung",
        "geldkonto" => "Bankkonten, Kassen und Zahlungsdienste",
        "bereich" => "Geschäftsbereiche",
        "kontakt" => "Kunden und Lieferanten",
        "steuerstatus" => "Besteuerung des Unternehmens mit Gültigkeitsbeginn",
        "beleg" => "Verzeichnis der Belege, die Dateien liegen im Ordner belege",
        "beleg_text" => "Aus den Belegen gelesener Text, für Suche und Vorschläge",
        "beleg_buchung" => "Zuordnung der Belege zu Buchungen",
        "rechnung" => "Ausgangsrechnungen, Inhalt als JSON",
        "angebot" => "Angebote, Inhalt als JSON",
        "mahnung" => "Zahlungserinnerungen und Mahnungen",
        "anlage" => "Anlagenverzeichnis",
        "bankumsatz" => "Eingelesene Kontoumsätze",
        "protokoll" => "Änderungsprotokoll, jede Prüfsumme schließt die vorige ein",
        "wiederholung" => "Vorlagen für wiederkehrende Buchungen",
        "nummernkreis" => "Kürzel der Nummernkreise je Gerät",
        "nummernstand" => "Zuletzt vergebene Rechnungsnummern",
        "einstellung" => "Einstellungen des Buches",
        _ => tabelle,
    };
}
