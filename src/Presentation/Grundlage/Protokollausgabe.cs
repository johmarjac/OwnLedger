using OwnLedger.Application;

namespace OwnLedger.Presentation.Grundlage;

internal static class Protokollausgabe
{
    public static string App { get; } = "OwnLedger " + typeof(Protokollausgabe).Assembly.GetName().Version!.ToString(3);

    public static Task<bool> Speichern(IFensterdienst fenster, Fehlerprotokoll protokoll) =>
        fenster.DateiSpeichern("Fehlerprotokoll speichern", "OwnLedger-Fehlerprotokoll.txt", async ziel => await ziel.WriteAsync(System.Text.Encoding.UTF8.GetBytes(protokoll.Bericht(App))));
}
