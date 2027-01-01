using OwnLedger.Application;

namespace OwnLedger.Presentation.Grundlage;

/// <summary>Die laufende Version, wie sie in Directory.Build.props steht.</summary>
public static class Programmversion
{
    public static string Nummer { get; } = typeof(Programmversion).Assembly.GetName().Version!.ToString(3);
    public static string Kurz { get; } = "v" + Nummer;
    public static string Voll { get; } = "OwnLedger " + Nummer;
}

internal static class Protokollausgabe
{

    public static Task<bool> Speichern(IFensterdienst fenster, Fehlerprotokoll protokoll) =>
        fenster.DateiSpeichern("Fehlerprotokoll speichern", "OwnLedger-Fehlerprotokoll.txt", async ziel => await ziel.WriteAsync(System.Text.Encoding.UTF8.GetBytes(protokoll.Bericht(Programmversion.Voll))));
}
