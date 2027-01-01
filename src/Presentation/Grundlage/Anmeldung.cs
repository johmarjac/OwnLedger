using OwnLedger.Application.Tresor;

namespace OwnLedger.Presentation.Grundlage;

internal static class Anmeldung
{
    public static Task Zeigen(IDialoge dialoge, IOneDrive oneDrive) => dialoge.WaehrendDessen("Anmeldung bei Microsoft",
        "Melde dich im Browser an, der sich gerade öffnet. OwnLedger bekommt nur Zugriff auf einen eigenen Ordner in deinem OneDrive und erfährt dein Passwort nicht.", oneDrive.Anmelden);
}
