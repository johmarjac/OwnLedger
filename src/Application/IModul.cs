namespace Buchhaltung.Application;

/// <summary>
/// Ein Bereich der Anwendung, den der Benutzer ein- und ausschalten kann.
/// Module werden mit der App ausgeliefert, nachladbarer Fremdcode ist nicht vorgesehen.
/// </summary>
public interface IModul
{
    /// <summary>Dauerhafte Kennung, wird in den Einstellungen gespeichert.</summary>
    string Id { get; }

    string Name { get; }

    /// <summary>Kernmodule lassen sich nicht abschalten.</summary>
    bool IstKern { get; }
}
