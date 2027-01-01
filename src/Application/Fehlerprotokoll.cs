using System.Diagnostics;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace OwnLedger.Application;

/// <summary>
/// Technisches Protokoll auf diesem Gerät, das der Benutzer ansehen und selbst weitergeben kann. Die App verschickt es nie.
/// Es enthält Fehlerart, Programmstelle und Fehlernummern, aber keine Meldungstexte: Darin könnten Namen, Beträge oder Pfade stehen.
/// </summary>
public sealed class Fehlerprotokoll(Datenordner ordner, TimeProvider uhr) : TraceListener
{
    private const string Kategorie = "OwnLedger";
    private const int Hoechstgroesse = 200_000;
    private readonly string _datei = Path.Combine(ordner.Pfad, "fehlerprotokoll.txt");
    private readonly Lock _sperre = new();

    /// <summary>Vermerkt einen Fehler. Die Stelle ist ein fester Text aus dem Programm.</summary>
    public static void Fehler(string stelle, Exception fehler)
    {
        var text = new StringBuilder("FEHLER ").Append(stelle);
        for (var (e, tiefe) = (fehler, 0); e is not null && tiefe < 6; e = e.InnerException, tiefe++)
        {
            text.Append("\n  ").Append(e.GetType().FullName).Append(" 0x").Append(e.HResult.ToString("X8"));
            if (Nummer(e) is { } nummer) text.Append(' ').Append(nummer);
            // Nur Programmstellen: Dazwischen kann Android Meldungstexte einfügen.
            foreach (var zeile in (e.StackTrace ?? "").Split('\n').Select(z => z.Trim()).Where(z => z.StartsWith("at ", StringComparison.Ordinal)).Take(25))
                text.Append("\n    ").Append(zeile.Split(" in ", 2)[0]);
        }
        Trace.WriteLine(text.ToString(), Kategorie);
    }

    /// <summary>Vermerkt einen Schritt, damit sich ein Fehler einordnen lässt. Keine Inhalte und keine Namen übergeben.</summary>
    public static void Vermerk(string text) => Trace.WriteLine(text, Kategorie);

    private static string? Nummer(Exception e) => e switch
    {
        HttpRequestException h => $"{h.HttpRequestError} {(int?)h.StatusCode}".TrimEnd(),
        SocketException s => s.SocketErrorCode.ToString(),
        _ => null,
    };

    public string Lesen()
    {
        lock (_sperre)
        {
            try { return File.Exists(_datei) ? File.ReadAllText(_datei) : ""; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
        }
    }

    /// <summary>Das Protokoll mit Angaben zur App und zum System, zum Weitergeben.</summary>
    public string Bericht(string version) =>
        $"{version}\n{RuntimeInformation.OSDescription} ({RuntimeInformation.RuntimeIdentifier}), {RuntimeInformation.FrameworkDescription}\nZeiten in UTC\n\n{Lesen()}";

    public void Leeren()
    {
        lock (_sperre) File.Delete(_datei);
    }

    public override void WriteLine(string? message, string? category)
    {
        // Andere Ausgaben, etwa von der Oberfläche, können Inhalte enthalten und bleiben draußen.
        if (category != Kategorie) return;
        lock (_sperre)
        {
            try
            {
                Directory.CreateDirectory(ordner.Pfad);
                if (new FileInfo(_datei) is { Exists: true, Length: > Hoechstgroesse }) File.WriteAllText(_datei, File.ReadAllText(_datei)[(Hoechstgroesse / 2)..]);
                File.AppendAllText(_datei, $"{uhr.GetUtcNow():yyyy-MM-dd HH:mm:ss} {message}\n");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // Ein volles Gerät darf nicht noch mehr Fehler auslösen.
        }
    }

    public override void Write(string? message) { }
    public override void WriteLine(string? message) { }
}
