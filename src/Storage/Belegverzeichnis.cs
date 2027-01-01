using System.Text;

namespace OwnLedger.Storage;

/// <summary>
/// Merkt sich, welche Belege am Speicherort liegen. Ohne diese Liste müsste jedes Synchronisieren alle Dateinamen abfragen.
/// Erste Zeile: Kennung des Speicherorts, danach je Zeile ein Beleg. Fehlt ein Eintrag, wird der Beleg nur einmal zu viel übertragen.
/// </summary>
internal sealed class Belegverzeichnis(string datei)
{
    private static readonly Lock Sperre = new();

    /// <summary>Null, wenn für diesen Speicherort noch nichts bekannt ist.</summary>
    public HashSet<Guid>? Lesen(string kennung)
    {
        lock (Sperre)
        {
            if (!File.Exists(datei)) return null;
            var zeilen = File.ReadAllLines(datei);
            return zeilen.Length > 0 && zeilen[0] == kennung ? [.. zeilen.Skip(1).Select(z => Guid.TryParseExact(z, "N", out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty)] : null;
        }
    }

    public void Ersetzen(string kennung, IEnumerable<Guid> belege)
    {
        lock (Sperre) Dateien.Ersetzen(datei, Encoding.UTF8.GetBytes(string.Concat(belege.Select(b => b.ToString("N")).Prepend(kennung).Select(z => z + "\n"))));
    }

    public void Ergaenzen(string kennung, Guid beleg)
    {
        lock (Sperre)
            if (File.Exists(datei) && File.ReadLines(datei).FirstOrDefault() == kennung) File.AppendAllText(datei, beleg.ToString("N") + "\n");
    }
}
