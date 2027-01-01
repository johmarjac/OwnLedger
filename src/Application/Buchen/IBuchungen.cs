using OwnLedger.Domain;
using OwnLedger.Domain.Buchen;

namespace OwnLedger.Application.Buchen;

/// <summary>Einschränkung einer Buchungsliste. Leere Felder schränken nicht ein.</summary>
public sealed record Buchungsfilter(
    DateOnly? Von = null, DateOnly? Bis = null, string Suche = "", Buchungsart? Art = null,
    long? GeldkontoId = null, long? KategorieId = null, long? KontaktId = null, bool NurOffene = false, bool NurOhneBeleg = false);

/// <summary>Zeile einer Buchungsliste, mit Namen statt Kennungen.</summary>
public sealed record Buchungszeile(
    long Id, Buchungsart Art, DateOnly Tag, bool Bezahlt, string Text, string Kategorie, string Kontakt, string Konto,
    Geldbetrag Betrag, int Belege, bool Fest, bool IstStorno, bool Storniert)
{
    /// <summary>Betrag aus Sicht des Unternehmens: Ausgaben negativ, Umbuchungen neutral.</summary>
    public Geldbetrag Wirkung => Art is Buchungsart.Ausgabe or Buchungsart.Privatentnahme ? -Betrag : Betrag;
}

public interface IBuchungen
{
    IReadOnlyList<Buchungszeile> Suchen(Buchungsfilter filter);
    Buchung Lesen(long id);

    /// <summary>Alle Buchungen mit Positionen, für Auswertungen und Export.</summary>
    IReadOnlyList<Buchung> Alle();

    /// <summary>Legt an oder ändert. Festgeschriebene Buchungen werden abgelehnt.</summary>
    long Speichern(Buchung buchung);

    /// <summary>Löscht eine nicht festgeschriebene Buchung. Ihr Inhalt bleibt im Änderungsprotokoll.</summary>
    void Loeschen(long id);

    /// <summary>Hebt eine Buchung durch eine Gegenbuchung auf und schreibt beide fest. Liefert die Gegenbuchung.</summary>
    long Stornieren(long id);

    /// <summary>Schreibt alle bezahlten Buchungen bis zu diesem Tag fest. Liefert die Anzahl.</summary>
    int Festschreiben(DateOnly bis);

    /// <summary>Trägt die Zahlung einer offenen Ausgabe nach.</summary>
    void Bezahlen(long id, DateOnly tag, long geldkontoId);

    IReadOnlyList<Wiederholung> Wiederholungen();
    long Speichern(Wiederholung wiederholung);
    void WiederholungLoeschen(long id);

    /// <summary>Bucht den nächsten Termin einer Wiederholung.</summary>
    long TerminBuchen(long wiederholungId);

    /// <summary>Überspringt den nächsten Termin.</summary>
    void TerminUeberspringen(long wiederholungId);
}

/// <param name="IstRechnung">Original einer eigenen, festgeschriebenen Rechnung.</param>
public sealed record Beleg(Guid Id, string Name, string Typ, long Groesse, string Pruefsumme, DateTimeOffset Hinzugefuegt, DateOnly? Datum, string Notiz, IReadOnlyList<long> Buchungen, bool IstRechnung = false)
{
    public bool IstBild => Typ.StartsWith("image/", StringComparison.Ordinal);
    public bool IstPdf => Typ == "application/pdf";
    public bool IstXml => Typ == "application/xml";
}

public interface IBelege
{
    IReadOnlyList<Beleg> Suchen(string suche = "", bool nurOhneBuchung = false);
    IReadOnlyList<Beleg> ZuBuchung(long buchungId);

    /// <summary>Nimmt einen Beleg auf. Derselbe Inhalt wird nicht doppelt abgelegt, dann kommt der vorhandene zurück.</summary>
    Beleg Aufnehmen(string dateiname, byte[] inhalt);

    /// <summary>Liegt der Beleg auf diesem Gerät? Sonst holt <see cref="Inhalt"/> ihn erst vom Speicherort.</summary>
    bool Vorhanden(Beleg beleg);

    /// <summary>Liefert den unveränderten Originalinhalt. Kann dauern, also nicht aus der Oberfläche aufrufen.</summary>
    byte[] Inhalt(Beleg beleg);

    void Beschreiben(Guid id, string name, DateOnly? datum, string notiz);
    void Zuordnen(Guid id, long buchungId);
    void Loesen(Guid id, long buchungId);

    /// <summary>Löscht einen Beleg, der zu keiner Buchung gehört.</summary>
    void Loeschen(Guid id);
}

public interface IBelegtexte
{
    /// <summary>Liest den Text aller Belege, für die er noch fehlt, und danach bei jeder Änderung auch den der neuen.</summary>
    Task Erschliessen();

    /// <summary>Text eines Belegs, leer wenn noch keiner bekannt ist.</summary>
    string Text(Guid beleg);

    /// <summary>Text eines Belegs mit den Zeilen, wie sie auf dem Beleg stehen. Wartet, falls er gerade noch gelesen wird. Leer, wenn dieses Gerät ihn nicht lesen kann.</summary>
    Task<string> Zeilen(Beleg beleg);
}
