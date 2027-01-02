namespace OwnLedger.Storage;

internal static class Dateien
{
    public static string Belegname(Guid id) => id.ToString("N") + ".bin";

    /// <summary>Kennung aus einem Dateinamen. Alles andere wird ignoriert, damit fremde Namen nie zu Pfaden werden.</summary>
    public static Guid? BelegId(string name) =>
        name.EndsWith(".bin", StringComparison.Ordinal) && Guid.TryParseExact(name[..^4], "N", out var id) ? id : null;

    public static IEnumerable<Guid> Belege(string ordner) =>
        Directory.Exists(ordner) ? Directory.EnumerateFiles(ordner).Select(p => BelegId(Path.GetFileName(p))).OfType<Guid>() : [];

    /// <summary>Schreibt vollständig in eine Nebendatei und ersetzt dann das Ziel. Ein Absturz hinterlässt nie eine halbe Datei.</summary>
    public static void Ersetzen(string pfad, byte[] inhalt)
    {
        using (var datei = new FileStream(pfad + ".neu", FileMode.Create, FileAccess.Write))
        {
            datei.Write(inhalt);
            datei.Flush(flushToDisk: true);
        }
        File.Move(pfad + ".neu", pfad, overwrite: true);
    }

    public static async Task Ersetzen(string pfad, Stream inhalt, CancellationToken abbruch = default)
    {
        await using (var datei = new FileStream(pfad + ".neu", FileMode.Create, FileAccess.Write))
        {
            await inhalt.CopyToAsync(datei, abbruch);
            datei.Flush(flushToDisk: true);
        }
        File.Move(pfad + ".neu", pfad, overwrite: true);
    }
}
