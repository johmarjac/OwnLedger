namespace Buchhaltung.Application;

/// <summary>
/// Einstellungen, die nur für dieses Gerät gelten und schon vor dem Entsperren gebraucht werden.
/// Sie liegen unverschlüsselt, Geschäftsdaten gehören nicht hierher.
/// </summary>
public interface IGeraeteEinstellungen
{
    string? Lesen(string schluessel);

    void Schreiben(string schluessel, string wert);
}

/// <summary>Privater Ordner der App auf diesem Gerät.</summary>
public sealed record Datenordner(string Pfad);
