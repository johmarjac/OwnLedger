namespace OwnLedger.Application.Tresor;

/// <summary>Eine Angabe, die der Benutzer zum Anmelden macht.</summary>
/// <param name="Beispiel">Steht blass im leeren Feld.</param>
public sealed record Anmeldefeld(string Schluessel, string Titel, string Beispiel = "", bool Geheim = false, bool Pflicht = true, bool Mehrzeilig = false, bool Schalter = false);

/// <summary>
/// Synchronisieren direkt über einen Dienst oder Server des Benutzers. Übertragen werden nur verschlüsselte Dateien.
/// Ohne Anmeldung durch den Benutzer entsteht keine Verbindung.
/// </summary>
public interface ICloudkonto
{
    /// <summary>Kurzname in Kennungen, zum Beispiel „onedrive“.</summary>
    string Schluessel { get; }

    string Name { get; }

    /// <summary>Was beim Anmelden geschieht und worauf OwnLedger Zugriff bekommt.</summary>
    string Hinweis { get; }

    /// <summary>Angaben vor dem Anmelden. Leer, wenn alles im Browser geschieht.</summary>
    IReadOnlyList<Anmeldefeld> Felder { get; }

    /// <summary>Gespeicherte Angaben zum Ausfüllen beim erneuten Anmelden, ohne Geheimnisse.</summary>
    IReadOnlyDictionary<string, string> Vorgaben { get; }

    /// <summary>False, wenn die App ohne Anmeldekennung gebaut wurde oder das Gerät die Anmeldung nicht kann.</summary>
    bool Verfuegbar { get; }

    bool Angemeldet { get; }

    /// <summary>Der Anbieter nimmt die gespeicherte Anmeldung nicht mehr an, oder sie fehlt. Bekannt erst nach dem ersten Versuch.</summary>
    bool AnmeldungAbgelaufen { get; }

    /// <exception cref="ServerUnbekanntException">Der Benutzer muss den Fingerabdruck des Servers bestätigen. Danach noch einmal mit <see cref="ServerUnbekanntException.Feld"/> aufrufen.</exception>
    Task Anmelden(IReadOnlyDictionary<string, string>? eingaben, CancellationToken abbruch);

    void Abmelden();

    /// <summary>Namen der Tresorordner.</summary>
    Task<IReadOnlyList<string>> Ordner();

    /// <summary>Ordner für diesen Tresor: der schon vorhandene oder ein neuer Name.</summary>
    Task<string> OrdnerFuer(Tresoreintrag tresor);

    /// <summary>Kennung eines Ordners für <see cref="ITresordienst.SpeicherortSetzen"/>.</summary>
    string Kennung(string ordner);
}

/// <summary>Der Server weist sich mit einem Schlüssel aus, den niemand beglaubigt hat.</summary>
public sealed class ServerUnbekanntException(string fingerabdruck) : FachlicherFehler("Der Server ist noch nicht bestätigt.")
{
    public const string Feld = "fingerabdruck";
    public string Fingerabdruck { get; } = fingerabdruck;
}
