using OwnLedger.Domain.Steuern;

namespace OwnLedger.Application.Auswertungen;

/// <param name="Dauerfrist">Dauerfristverlängerung nach § 46 UStDV ist genehmigt.</param>
/// <param name="Ausgeblendet">Kacheln der Übersicht, die der Benutzer nicht sehen will.</param>
public sealed record Auswertungseinstellungen(bool Dauerfrist = false, IReadOnlyList<string>? Ausgeblendet = null);

public interface IAuswertungen
{
    Auswertungseinstellungen Einstellungen();
    void Speichern(Auswertungseinstellungen einstellungen);

    /// <summary>Jahre mit Buchungen und das laufende Jahr, neuestes zuerst.</summary>
    IReadOnlyList<int> Jahre();

    Eur Eur(int jahr);
    Umsatzsteuer Umsatzsteuer(Steuerzeitraum zeitraum);
    Kleinunternehmergrenze Kleinunternehmergrenze(int jahr);

    byte[] AlsCsv(Eur eur);
    byte[] AlsCsv(Umsatzsteuer umsatzsteuer);
}

public interface IVollexport
{
    /// <summary>
    /// Schreibt alle Daten, Belege und Auswertungen unverschlüsselt als ZIP in offenen Formaten.
    /// </summary>
    void Schreiben(Stream ziel);
}
