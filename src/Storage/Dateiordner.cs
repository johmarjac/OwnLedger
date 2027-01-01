using OwnLedger.Application.Tresor;

namespace OwnLedger.Storage;

/// <summary>Speicherort in einem gewöhnlichen Ordner, auch auf Netzlaufwerken.</summary>
public sealed class Dateiordner(string pfad) : ISpeicherort
{
    public string Name => pfad;

    public Task<bool> Erreichbar() => Task.Run(() => Directory.Exists(pfad));

    public Task<IReadOnlyList<string>> Auflisten(string ordner) => Task.Run<IReadOnlyList<string>>(() =>
    {
        var ganz = Path.Combine(pfad, ordner);
        return Directory.Exists(ganz) ? [.. Directory.EnumerateFiles(ganz).Select(p => Path.GetFileName(p)!)] : [];
    });

    public Task<IReadOnlyDictionary<string, long>> Groessen(string ordner) => Task.Run<IReadOnlyDictionary<string, long>>(() =>
    {
        var ganz = new DirectoryInfo(Path.Combine(pfad, ordner));
        return ganz.Exists ? ganz.EnumerateFiles().ToDictionary(d => d.Name, d => d.Length) : [];
    });

    public Task<Stream?> Lesen(string datei)
    {
        var ganz = Path.Combine(pfad, datei);
        return Task.FromResult<Stream?>(File.Exists(ganz) ? new FileStream(ganz, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete) : null);
    }

    public Task Schreiben(string datei, Stream inhalt)
    {
        var ganz = Path.Combine(pfad, datei);
        // Der Hauptordner wird nie angelegt: fehlt er, ist wahrscheinlich nur das Laufwerk nicht verbunden.
        if (!Directory.Exists(pfad)) throw new DirectoryNotFoundException(pfad);
        Directory.CreateDirectory(Path.GetDirectoryName(ganz)!);
        return Dateien.Ersetzen(ganz, inhalt);
    }

    public Task Umbenennen(string datei, string neuerName) => Task.Run(() =>
    {
        var ganz = Path.Combine(pfad, datei);
        File.Move(ganz, Path.Combine(Path.GetDirectoryName(ganz)!, neuerName), overwrite: true);
    });

    public Task Loeschen(string datei) => Task.Run(() => File.Delete(Path.Combine(pfad, datei)));
}

/// <summary>Kennung ist der Ordnerpfad. Android bringt einen eigenen Anbieter mit.</summary>
public sealed class DateiordnerAnbieter : IOrdnerAnbieter
{
    public Task<ISpeicherort?> Oeffnen(string kennung) => Task.FromResult<ISpeicherort?>(new Dateiordner(kennung));
}
