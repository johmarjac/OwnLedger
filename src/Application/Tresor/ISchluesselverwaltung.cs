namespace OwnLedger.Application.Tresor;

public interface ISchluesselverwaltung
{
    /// <summary>Legt Schlüssel und Kopf für einen neuen Tresor an.</summary>
    NeuerSchluesselkopf Erstellen(string passwort);

    /// <exception cref="FalscherSchluesselException">Passwort passt nicht.</exception>
    /// <exception cref="KopfBeschaedigtException">Kopf ist unlesbar oder wurde verändert.</exception>
    Datenschluessel OeffnenMitPasswort(ReadOnlySpan<byte> kopf, string passwort);

    /// <inheritdoc cref="OeffnenMitPasswort"/>
    Datenschluessel OeffnenMitWiederherstellung(ReadOnlySpan<byte> kopf, string wiederherstellungsschluessel);

    /// <summary>Liefert einen neuen Kopf. Der Datenschlüssel bleibt gleich, die Daten müssen nicht neu verschlüsselt werden.</summary>
    byte[] PasswortAendern(ReadOnlySpan<byte> kopf, Datenschluessel schluessel, string neuesPasswort);

    /// <summary>Ersetzt den Wiederherstellungsschlüssel, der alte öffnet den neuen Kopf nicht mehr.</summary>
    (byte[] Kopf, string Wiederherstellungsschluessel) WiederherstellungErneuern(ReadOnlySpan<byte> kopf, Datenschluessel schluessel);

    /// <summary>Kennung des Tresors, ohne Schlüssel lesbar.</summary>
    Guid TresorId(ReadOnlySpan<byte> kopf);
}

public sealed record NeuerSchluesselkopf(byte[] Kopf, Datenschluessel Schluessel, string Wiederherstellungsschluessel);

public static class Passwortregel
{
    public const int Mindestlaenge = 10;

    /// <summary>Fehlertext oder null, wenn das Passwort verwendet werden darf.</summary>
    public static string? Pruefen(string? passwort) =>
        string.IsNullOrWhiteSpace(passwort) || passwort.Length < Mindestlaenge
            ? $"Das Passwort braucht mindestens {Mindestlaenge} Zeichen."
            : passwort.Distinct().Count() < 4 ? "Das Passwort besteht aus zu wenigen verschiedenen Zeichen." : null;
}
