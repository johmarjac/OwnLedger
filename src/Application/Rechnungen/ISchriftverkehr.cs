using OwnLedger.Domain.Rechnungen;

namespace OwnLedger.Application.Rechnungen;

/// <param name="Antwort">Angenommen oder Abgelehnt, sobald der Kunde sich entschieden hat.</param>
/// <param name="RechnungId">Rechnung, die aus dem Angebot entstanden ist.</param>
public sealed record Angebotsstand(Rechnung Angebot, string Kunde, Angebotsstatus? Antwort, long? RechnungId)
{
    public Angebotsstatus Status(DateOnly heute) => !Angebot.Fest ? Angebotsstatus.Entwurf : Antwort ?? (Angebot.GueltigBis < heute ? Angebotsstatus.Abgelaufen : Angebotsstatus.Offen);
}

public interface IAngebote
{
    /// <summary>Alle Angebote, Entwürfe ganz oben, dann die neuesten.</summary>
    IReadOnlyList<Angebotsstand> Alle();
    Angebotsstand Lesen(long id);
    long Speichern(Rechnung entwurf);
    void Loeschen(long id);

    /// <summary>Vergibt die Nummer und legt das PDF unveränderlich ab.</summary>
    void Ausstellen(long id);
    byte[] Dokument(long id);

    /// <summary>Merkt sich die Entscheidung des Kunden, null nimmt sie zurück.</summary>
    void Beantworten(long id, Angebotsstatus? antwort);

    /// <summary>Legt aus dem Angebot einen Rechnungsentwurf an und merkt es als angenommen. Liefert die Rechnung.</summary>
    long InRechnung(long id, DateOnly tag);
}

public interface IMahnungen
{
    /// <summary>Bisherige Mahnungen zu einer Rechnung, älteste zuerst.</summary>
    IReadOnlyList<Mahnung> Zu(long rechnungId);

    /// <summary>Nächste Stufe mit Text und Frist, noch nicht gespeichert.</summary>
    Mahnung Vorlage(long rechnungId, DateOnly tag);
    byte[] Vorschau(Mahnung mahnung);
    long Erstellen(Mahnung mahnung);
    byte[] Dokument(long id);
}
