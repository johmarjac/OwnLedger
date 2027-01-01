using OwnLedger.Domain.Steuern;

namespace OwnLedger.Domain.Stammdaten;

/// <summary>Das eigene Unternehmen, wie es auf Rechnungen und im Export steht.</summary>
public sealed record Unternehmen(
    string Name = "", string Inhaber = "", string Strasse = "", string Plz = "", string Ort = "",
    string Steuernummer = "", string UstId = "", string Email = "", string Telefon = "",
    string Iban = "", string Bic = "", string Bank = "");

public sealed record Kontakt(
    long Id, string Name, bool IstKunde, bool IstLieferant,
    string Zusatz = "", string Strasse = "", string Plz = "", string Ort = "", string Land = "DE",
    string UstId = "", string Email = "", string Telefon = "", string Kaeuferreferenz = "", string Notiz = "", bool Aktiv = true)
{
    /// <summary>Diesen Text liest die Vorlesefunktion des Geräts.</summary>
    public override string ToString() => Name;
}

public enum Buchungsrichtung { Einnahme, Ausgabe }

/// <param name="AbzugProzent">Als Betriebsausgabe abziehbarer Teil, zum Beispiel 70 bei Bewirtung.</param>
/// <param name="Vorsteuer">Ob gezahlte Umsatzsteuer grundsätzlich als Vorsteuer abziehbar ist.</param>
public sealed record Kategorie(
    long Id, string Name, Buchungsrichtung Richtung, EurPosten Posten, Steuerfall Steuerfall = Steuerfall.Steuerpflichtig,
    decimal Satz = 19, int AbzugProzent = 100, bool Vorsteuer = true, bool Aktiv = true)
{
    /// <summary>Diesen Text liest die Vorlesefunktion des Geräts.</summary>
    public override string ToString() => Name;
}

public sealed record Geschaeftsbereich(long Id, string Name, bool Aktiv = true);

public enum Geldkontoart { Bank, Kasse, Zahlungsdienst, Sonstiges }

public sealed record Geldkonto(long Id, string Name, Geldkontoart Art, string Iban, Geldbetrag Anfangsbestand, DateOnly AnfangAm, bool Aktiv = true);
