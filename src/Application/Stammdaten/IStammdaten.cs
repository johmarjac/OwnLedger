using OwnLedger.Domain;
using OwnLedger.Domain.Stammdaten;
using OwnLedger.Domain.Steuern;

namespace OwnLedger.Application.Stammdaten;

public sealed record Kontostand(Geldkonto Konto, Geldbetrag Saldo);

/// <summary>
/// Stammdaten des Unternehmens. Speichern legt bei Id 0 neu an und liefert die Id.
/// Benutzte Einträge werden nicht gelöscht, sondern stillgelegt.
/// </summary>
public interface IStammdaten
{
    Unternehmen Unternehmen();
    void Speichern(Unternehmen unternehmen);

    IReadOnlyList<Steuerstatus> Steuerstatus();
    void Speichern(Steuerstatus status);
    void SteuerstatusLoeschen(DateOnly ab);

    IReadOnlyList<Kontakt> Kontakte();
    long Speichern(Kontakt kontakt);

    IReadOnlyList<Kategorie> Kategorien();
    long Speichern(Kategorie kategorie);

    IReadOnlyList<Geschaeftsbereich> Bereiche();
    long Speichern(Geschaeftsbereich bereich);

    IReadOnlyList<Geldkonto> Geldkonten();
    long Speichern(Geldkonto konto);

    /// <summary>Kontostände zum Ende eines Tages, sonst über alle Buchungen.</summary>
    IReadOnlyList<Kontostand> Kontostaende(DateOnly? bis = null);

    /// <summary>Entfernt einen unbenutzten Eintrag. Liefert false, wenn er benutzt und deshalb nur stillgelegt wurde.</summary>
    bool Entfernen(Kontakt kontakt);
    bool Entfernen(Kategorie kategorie);
    bool Entfernen(Geschaeftsbereich bereich);
    bool Entfernen(Geldkonto konto);
}
