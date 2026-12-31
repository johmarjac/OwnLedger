namespace OwnLedger.Application.Rechnungen;

public sealed record ERechnungspartner(string Name, string Strasse, string Plz, string Ort, string Land, string UstId, string Steuernummer, string Email);
public sealed record ERechnungsposten(string Text, decimal Menge, string Einheit, decimal Preis, decimal Netto, decimal? Satz);
public sealed record ERechnungssteuer(string Art, decimal? Satz, decimal Netto, decimal Steuer, string Grund);

/// <summary>Gelesener Inhalt einer empfangenen E-Rechnung, unabhängig vom Format.</summary>
public sealed record ERechnung(
    string Format, string Nummer, DateOnly? Datum, string Art, string Waehrung, ERechnungspartner Verkaeufer, ERechnungspartner Kaeufer,
    DateOnly? LeistungVon, DateOnly? LeistungBis, DateOnly? Faellig, string Iban, string Zahlungsbedingung, IReadOnlyList<string> Hinweise,
    IReadOnlyList<ERechnungsposten> Posten, IReadOnlyList<ERechnungssteuer> Steuern,
    decimal PostenSumme, decimal Abzuege, decimal Zuschlaege, decimal Netto, decimal Steuer, decimal Brutto, decimal Vorausgezahlt, decimal Rundung, decimal Zahlbetrag)
{
    public bool IstGutschrift => Art is "381" or "261" or "262" or "296" or "308" or "396" or "420" or "458" or "532" or "83";

    /// <summary>Rechnerische und inhaltliche Grundprüfung. Sie ersetzt keine vollständige Prüfung gegen die Norm.</summary>
    public IReadOnlyList<string> Pruefen()
    {
        var fehler = new List<string>();
        void wenn(bool falsch, string text) { if (falsch) fehler.Add(text); }
        static bool anders(decimal a, decimal b) => Math.Abs(a - b) > 0.02m;
        wenn(Nummer.Length == 0, "Die Rechnungsnummer fehlt.");
        wenn(Datum is null, "Das Rechnungsdatum fehlt.");
        wenn(Verkaeufer.Name.Length == 0 || Verkaeufer.Ort.Length == 0, "Name oder Anschrift des Ausstellers fehlt.");
        wenn(Verkaeufer.UstId.Length == 0 && Verkaeufer.Steuernummer.Length == 0, "Steuernummer oder USt-IdNr. des Ausstellers fehlt.");
        wenn(Kaeufer.Name.Length == 0, "Der Empfänger fehlt.");
        wenn(Posten.Count == 0, "Die Rechnung hat keine Posten.");
        wenn(anders(Posten.Sum(p => p.Netto), PostenSumme), "Die Summe der Posten stimmt nicht.");
        wenn(anders(PostenSumme - Abzuege + Zuschlaege, Netto), "Die Nettosumme stimmt nicht.");
        wenn(anders(Steuern.Sum(s => s.Netto), Netto), "Die Beträge je Steuersatz ergeben nicht die Nettosumme.");
        wenn(anders(Steuern.Sum(s => s.Steuer), Steuer), "Die Steuerbeträge ergeben nicht die Steuersumme.");
        wenn(Steuern.Any(s => Math.Abs(decimal.Round(s.Netto * (s.Satz ?? 0) / 100, 2, MidpointRounding.AwayFromZero) - s.Steuer) > 0.02m * Math.Max(1, Posten.Count)), "Ein Steuerbetrag passt nicht zum Steuersatz.");
        wenn(anders(Netto + Steuer, Brutto), "Netto und Steuer ergeben nicht den Bruttobetrag.");
        wenn(anders(Brutto - Vorausgezahlt + Rundung, Zahlbetrag), "Der Zahlbetrag stimmt nicht.");
        return fehler;
    }
}

public interface IERechnungsleser
{
    /// <summary>Liest XRechnung (CII oder UBL) und ZUGFeRD. Liefert null, wenn die Datei keine E-Rechnung enthält.</summary>
    ERechnung? Lesen(byte[] datei);
}
