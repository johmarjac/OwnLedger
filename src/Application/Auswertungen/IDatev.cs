using OwnLedger.Domain.Steuern;

namespace OwnLedger.Application.Auswertungen;

/// <summary>Übergabe der Buchungen an eine Steuerkanzlei im DATEV-Format.</summary>
public interface IDatev
{
    Kontenplan Plan();
    void Speichern(Kontenplan plan);
    Buchungsstapel Berechnen(Steuerzeitraum zeitraum);

    /// <summary>Datei im EXTF-Format. Fehlt noch ein Konto, kommt eine Meldung statt einer unvollständigen Datei.</summary>
    byte[] Schreiben(Steuerzeitraum zeitraum);
}
