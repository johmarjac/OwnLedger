using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using OwnLedger.Application;

namespace OwnLedger.Presentation.Grundlage;

public sealed record GewaehlteDatei(string Name, byte[] Inhalt);

/// <summary>Dateiauswahl und Zwischenablage des Betriebssystems.</summary>
public interface IFensterdienst
{
    Task<IReadOnlyList<GewaehlteDatei>> DateienOeffnen(string titel, bool mehrere, params string[] endungen);

    /// <summary>Öffnet eine große Datei zum Lesen, ohne sie ganz in den Speicher zu holen.</summary>
    Task<Stream?> DateiOeffnen(string titel, params string[] endungen);

    /// <summary>Lässt den Benutzer ein Ziel wählen und schreibt dorthin. False bei Abbruch.</summary>
    Task<bool> DateiSpeichern(string titel, string vorschlag, Func<Stream, Task> schreiben);

    /// <summary>Kennung eines gewählten Ordners, die auch nach einem Neustart gilt. Null bei Abbruch.</summary>
    Task<string?> OrdnerWaehlen(string titel);

    Task Kopieren(string text);
}

public sealed class Fensterdienst : IFensterdienst
{
    public const int HoechstgroesseMb = 50;

    /// <summary>Wird von der Wurzelansicht gesetzt, solange sie sichtbar ist.</summary>
    public TopLevel? Fenster { get; set; }

    private TopLevel Aktiv => Fenster ?? throw new InvalidOperationException("Kein Fenster.");

    public async Task<IReadOnlyList<GewaehlteDatei>> DateienOeffnen(string titel, bool mehrere, params string[] endungen)
    {
        var ergebnis = new List<GewaehlteDatei>();
        foreach (var datei in await Aktiv.StorageProvider.OpenFilePickerAsync(new() { Title = titel, AllowMultiple = mehrere, FileTypeFilter = Filter(endungen) }))
        {
            using (datei)
            {
                await using var quelle = await datei.OpenReadAsync();
                using var speicher = new MemoryStream();
                var puffer = new byte[81920];
                int gelesen;
                while ((gelesen = await quelle.ReadAsync(puffer)) > 0)
                {
                    if (speicher.Length + gelesen > HoechstgroesseMb * 1024L * 1024) throw new FachlicherFehler($"„{datei.Name}“ ist größer als {HoechstgroesseMb} MB.");
                    speicher.Write(puffer, 0, gelesen);
                }
                ergebnis.Add(new(datei.Name, speicher.ToArray()));
            }
        }
        return ergebnis;
    }

    public async Task<Stream?> DateiOeffnen(string titel, params string[] endungen) =>
        (await Aktiv.StorageProvider.OpenFilePickerAsync(new() { Title = titel, FileTypeFilter = Filter(endungen) })).FirstOrDefault() is { } datei ? await datei.OpenReadAsync() : null;

    public async Task<bool> DateiSpeichern(string titel, string vorschlag, Func<Stream, Task> schreiben)
    {
        using var datei = await Aktiv.StorageProvider.SaveFilePickerAsync(new() { Title = titel, SuggestedFileName = vorschlag, ShowOverwritePrompt = true });
        if (datei is null) return false;
        try
        {
            await using var ziel = await datei.OpenWriteAsync();
            await schreiben(ziel);
            return true;
        }
        catch
        {
            // Eine halbe Datei sähe später aus wie eine fertige.
            try { await datei.DeleteAsync(); }
            catch (Exception e) { Fehlerprotokoll.Fehler("Halbe Datei löschen", e); }
            throw;
        }
    }

    public async Task<string?> OrdnerWaehlen(string titel)
    {
        using var ordner = (await Aktiv.StorageProvider.OpenFolderPickerAsync(new() { Title = titel })).FirstOrDefault();
        if (ordner is null) return null;
        if (!OperatingSystem.IsAndroid() && ordner.TryGetLocalPath() is { } pfad) return pfad;
        // Das Lesezeichen sichert die dauerhafte Berechtigung. Als Kennung dient die Adresse des Ordners selbst.
        if (await ordner.SaveBookmarkAsync() is null) throw new FachlicherFehler("Dieser Speicher erlaubt keinen dauerhaften Zugriff. Bitte wähle einen anderen Ordner.");
        return ordner.Path.OriginalString;
    }

    public async Task Kopieren(string text)
    {
        if (Aktiv.Clipboard is { } ablage) await ablage.SetTextAsync(text);
    }

    // Android kennt viele Endungen nicht als Typ, dort wird deshalb nicht gefiltert.
    private static FilePickerFileType[]? Filter(string[] endungen) =>
        endungen.Length == 0 || OperatingSystem.IsAndroid() ? null : [new("Passende Dateien") { Patterns = [.. endungen.Select(e => "*." + e)] }, FilePickerFileTypes.All];
}
