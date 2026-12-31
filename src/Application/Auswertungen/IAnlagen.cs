using OwnLedger.Domain;
using OwnLedger.Domain.Buchen;
using OwnLedger.Domain.Steuern;

namespace OwnLedger.Application.Auswertungen;

/// <summary>Zeile des Anlagenverzeichnisses für ein Jahr.</summary>
/// <param name="Zugang">Anschaffungskosten, wenn das Gut in diesem Jahr dazukam.</param>
/// <param name="Abgang">Restbuchwert beim Ausscheiden.</param>
public sealed record Anlagenzeile(Anlage Anlage, Geldbetrag Anfang, Geldbetrag Zugang, Geldbetrag Abschreibung, Geldbetrag Abgang, Geldbetrag Ende);

public interface IAnlagen
{
    IReadOnlyList<Anlage> Alle();
    long Speichern(Anlage anlage);
    void Loeschen(long id);

    /// <summary>Anschaffungen, zu denen noch keine Anlage erfasst ist.</summary>
    IReadOnlyList<Buchung> OhneAnlage();

    /// <summary>Neue Anlage mit Datum und Kosten der Buchung. Abziehbare Vorsteuer gehört nicht zu den Kosten (§ 9b EStG).</summary>
    Anlage Vorlage(Buchung buchung);

    IReadOnlyList<Anlagenzeile> Verzeichnis(int jahr);
    byte[] AlsCsv(int jahr);
}
