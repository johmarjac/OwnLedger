using OwnLedger.Domain;
using OwnLedger.Domain.Buchen;
using OwnLedger.Domain.Rechnungen;

namespace OwnLedger.Application.Rechnungen;

/// <param name="Praefix">Text vor der Nummer, zum Beispiel „RE-“.</param>
public sealed record Rechnungseinstellungen(int Zahlungsziel = 14, string Praefix = "", string Einleitung = "", string Schlusstext = "");

/// <summary>Rechnung mit allem, was sich nach dem Festschreiben noch ändert.</summary>
/// <param name="Bezahlt">Summe der Zahlungen abzüglich Rückzahlungen.</param>
/// <param name="Ausgebucht">Restbetrag, auf den verzichtet wurde, zum Beispiel Skonto oder Ausfall.</param>
public sealed record Rechnungsstand(Rechnung Rechnung, string Kunde, Geldbetrag Bezahlt, Geldbetrag Ausgebucht, DateOnly? AusgebuchtAm, long? StorniertDurch, Guid? BelegId)
{
    /// <summary>Noch zu zahlen. Negativ, wenn wir etwas zurückzahlen müssen.</summary>
    public Geldbetrag Offen => !Rechnung.Fest || Rechnung.IstStorno ? default : (StorniertDurch is null ? Rechnung.Brutto - Ausgebucht : default) - Bezahlt;

    public Rechnungsstatus Status(DateOnly heute) => this switch
    {
        { Rechnung.Fest: false } => Rechnungsstatus.Entwurf,
        { Rechnung.IstStorno: true } or { StorniertDurch: not null } => Rechnungsstatus.Storniert,
        { Offen.Cent: 0, AusgebuchtAm: not null } => Rechnungsstatus.Ausgebucht,
        { Offen.Cent: <= 0 } => Rechnungsstatus.Bezahlt,
        _ when Rechnung.Faellig < heute => Rechnungsstatus.Ueberfaellig,
        { Bezahlt.Cent: > 0 } => Rechnungsstatus.Teilbezahlt,
        _ => Rechnungsstatus.Offen,
    };
}

public interface IRechnungen
{
    Rechnungseinstellungen Einstellungen();
    void Speichern(Rechnungseinstellungen einstellungen);

    /// <summary>Reserviert dem ersten Gerät eines Buchs den Nummernkreis ohne Kürzel. Mehrfach aufrufbar.</summary>
    void GeraetAnmelden();

    /// <summary>Zuletzt vergebene laufende Nummer dieses Geräts im Jahr.</summary>
    int LetzteNummer(int jahr);

    /// <summary>Setzt den Zähler nach oben, zum Beispiel beim Umstieg von einem anderen Programm.</summary>
    void LetzteNummerSetzen(int jahr, int nummer);

    /// <summary>Alle Rechnungen, neueste zuerst, Entwürfe ganz oben.</summary>
    IReadOnlyList<Rechnungsstand> Alle();
    Rechnungsstand Lesen(long id);

    /// <summary>Speichert einen Entwurf. Er darf unvollständig sein.</summary>
    long Speichern(Rechnung entwurf);
    void Loeschen(long id);

    /// <summary>Fertiges PDF ohne Nummer, nichts wird gespeichert.</summary>
    byte[] Vorschau(Rechnung entwurf);

    /// <summary>Vergibt die Nummer, erzeugt das PDF mit eingebetteter E-Rechnung und legt beides unveränderlich ab.</summary>
    void Festschreiben(long id);

    /// <summary>Hebt eine Rechnung durch eine Stornorechnung auf. Liefert deren Id.</summary>
    long Stornieren(long id, DateOnly tag);

    /// <summary>Bucht eine Zahlung, negativ für eine Rückzahlung. Liefert die Buchung.</summary>
    long Zahlung(long id, DateOnly tag, Geldbetrag betrag, long geldkontoId);
    IReadOnlyList<Buchung> Zahlungen(long id);

    /// <summary>Verzichtet auf den offenen Rest.</summary>
    void Ausbuchen(long id, DateOnly tag);

    /// <summary>Originaldokument, wie es beim Festschreiben entstanden ist.</summary>
    byte[] Dokument(long id);

    /// <summary>XRechnung als einzelne XML-Datei, zum Beispiel für Behörden.</summary>
    byte[] XRechnung(long id);
}
