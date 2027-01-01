namespace OwnLedger.Application.Tresor;

/// <summary>
/// Abgleich direkt über das OneDrive des Benutzers. OwnLedger darf dort nur seinen eigenen Ordner „Apps/OwnLedger“ sehen.
/// Ohne Anmeldung durch den Benutzer entsteht keine Verbindung.
/// </summary>
public interface IOneDrive
{
    /// <summary>False, wenn die App ohne Anmeldekennung gebaut wurde oder das Gerät keine Anmeldung im Browser kann.</summary>
    bool Verfuegbar { get; }

    bool Angemeldet { get; }

    /// <summary>Microsoft nimmt die gespeicherte Anmeldung nicht mehr an, oder sie fehlt. Bekannt erst nach dem ersten Versuch.</summary>
    bool AnmeldungAbgelaufen { get; }

    /// <summary>Öffnet den Browser und wartet auf die Rückkehr.</summary>
    Task Anmelden(CancellationToken abbruch);

    void Abmelden();

    /// <summary>Namen der Tresorordner im OneDrive.</summary>
    Task<IReadOnlyList<string>> Ordner();

    /// <summary>Ordner für diesen Tresor: der schon vorhandene oder ein neuer Name.</summary>
    Task<string> OrdnerFuer(Tresoreintrag tresor);

    /// <summary>Kennung eines Ordners für <see cref="ITresordienst.SpeicherortSetzen"/>.</summary>
    string Kennung(string ordner);
}
