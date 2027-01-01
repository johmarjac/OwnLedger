using OwnLedger.Domain;
using OwnLedger.Domain.Buchen;

namespace OwnLedger.Application.Bank;

/// <summary>Inhalt einer Datei ab der Kopfzeile.</summary>
/// <param name="Hinweis">Was der Benutzer vor dem Einlesen wissen sollte, zum Beispiel ob die Kontostände aufgehen.</param>
public sealed record CsvTabelle(IReadOnlyList<string> Spalten, IReadOnlyList<IReadOnlyList<string>> Zeilen, string Hinweis = "");

/// <summary>Welche Spalte was enthält. Entweder ein Betrag mit Vorzeichen, ein Betrag mit Soll/Haben-Kennzeichen oder getrennte Spalten für Aus- und Eingang.</summary>
/// <param name="Gebuehr">Zahlungsdienste nennen ihre Gebühr oft getrennt vom Betrag. Sie wird ein eigener Umsatz.</param>
public sealed record Spaltenzuordnung(int? Tag = null, int? Betrag = null, int? Kennzeichen = null, int? Ausgang = null, int? Eingang = null, int? Partner = null, int? Iban = null, int? Zweck = null,
    int? Gebuehr = null, int? Waehrung = null, int? Status = null)
{
    public bool Vollstaendig => Tag is not null && (Betrag is not null || Ausgang is not null || Eingang is not null);
}

/// <param name="Betrag">Aus Sicht des Kontos: Eingang positiv, Ausgang negativ.</param>
public sealed record Kontoumsatz(DateOnly Tag, Geldbetrag Betrag, string Partner = "", string Iban = "", string Zweck = "");

public sealed record Einleseergebnis(int Neu, int Bekannt, int VorAnfangsbestand);

public enum Vorschlagsart { Vorhanden, Rechnung, OffeneAusgabe, WieZuletzt }

/// <param name="Vorlage">Buchung nach dem Muster der letzten mit demselben Partner.</param>
public sealed record Bankvorschlag(Vorschlagsart Art, string Text, long? BuchungId = null, long? RechnungId = null, Buchung? Vorlage = null);

public sealed record Bankumsatz(long Id, long GeldkontoId, Kontoumsatz Umsatz, Bankvorschlag? Vorschlag);

/// <summary>Übernimmt Kontoumsätze aus CSV-, Excel-, CAMT- und PDF-Dateien und gleicht sie mit Rechnungen und Buchungen ab.</summary>
public interface IBankimport
{
    /// <summary>Erkennt CAMT, Excel und PDF, sonst Zeichensatz, Trennzeichen und Kopfzeile einer CSV-Datei. Wirft einen fachlichen Fehler, wenn das nicht gelingt.</summary>
    CsvTabelle Lesen(byte[] datei);

    /// <summary>Zuordnung vom letzten Einlesen mit denselben Spalten, sonst nach den Spaltennamen geraten.</summary>
    Spaltenzuordnung Zuordnung(CsvTabelle tabelle);

    /// <summary>Wandelt um. Zeilen ohne Datum und Betrag, etwa Summen, fallen weg. Unlesbares wirft einen fachlichen Fehler mit Zeilenangabe.</summary>
    IReadOnlyList<Kontoumsatz> Umwandeln(CsvTabelle tabelle, Spaltenzuordnung zuordnung);

    /// <summary>Anzahl der Zeilen, die nicht zählen: fremde Währung, noch nicht ausgeführt oder abgebrochen.</summary>
    int Uebersprungen(CsvTabelle tabelle, Spaltenzuordnung zuordnung);

    /// <summary>Legt neue Umsätze ab. Schon eingelesene werden erkannt, auch wenn sich die Zeiträume zweier Dateien überschneiden.</summary>
    Einleseergebnis Einlesen(long geldkontoId, CsvTabelle tabelle, Spaltenzuordnung zuordnung);

    /// <summary>Umsätze ohne Buchung, älteste zuerst, mit Vorschlägen.</summary>
    IReadOnlyList<Bankumsatz> Offene();

    /// <summary>Führt den Vorschlag aus. Liefert die zugehörige Buchung.</summary>
    long Uebernehmen(Bankumsatz umsatz);

    /// <summary>Bucht den Umsatz als Zahlung dieser Rechnung.</summary>
    long AlsZahlung(Bankumsatz umsatz, long rechnungId);

    /// <summary>Verbindet mit einer gerade erfassten oder schon vorhandenen Buchung.</summary>
    void Zuordnen(long umsatzId, long buchungId);

    /// <summary>Blendet einen Umsatz dauerhaft aus.</summary>
    void Ignorieren(long umsatzId);

    /// <summary>Holt alle ausgeblendeten Umsätze zurück. Liefert die Anzahl.</summary>
    int IgnorierteZurueckholen();
}
