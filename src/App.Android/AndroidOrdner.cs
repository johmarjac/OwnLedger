using Android.Content;
using Android.Database;
using Android.Provider;
using OwnLedger.Application.Tresor;
using Uri = Android.Net.Uri;

namespace OwnLedger.App.Android;

/// <summary>
/// Speicherort in einem vom Benutzer freigegebenen Ordner. Android erlaubt nur den Zugriff über seinen
/// Dokumentenanbieter: Dateien haben dort Kennungen statt Pfade, und Namen dürfen doppelt vorkommen.
/// </summary>
public sealed class AndroidOrdner(string kennung) : ISpeicherort
{
    private const string Binaer = "application/octet-stream";

    private readonly Uri _baum = Uri.Parse(kennung)!;
    private readonly Dictionary<string, Dictionary<string, string>> _bekannt = [];

    private static ContentResolver Anbieter => global::Android.App.Application.Context.ContentResolver!;
    private string Wurzel => DocumentsContract.GetTreeDocumentId(_baum)!;

    public string Name => Wurzel;

    public Task<bool> Erreichbar(CancellationToken abbruch = default) => Task.Run(() =>
    {
        try { return Kinder(Wurzel) is not null; }
        catch (Exception e) when (e is Java.Lang.Exception or IOException) { return false; }
    });

    public Task<IReadOnlyDictionary<string, long>> Groessen(string ordner, CancellationToken abbruch = default) => Geschuetzt<IReadOnlyDictionary<string, long>>(() =>
        OrdnerId(ordner) is { } id ? Kinder(id)!.Where(k => !k.IstOrdner).DistinctBy(k => k.Name).ToDictionary(k => k.Name, k => k.Groesse) : []);

    public Task<Stream?> Lesen(string pfad, CancellationToken abbruch = default) => Geschuetzt(() =>
    {
        var (ordner, name) = Teilen(pfad);
        // Der Hauptordner wird immer frisch gelesen, dort tauschen andere Programme Dateien aus.
        if (!Inhalt(ordner, neu: ordner.Length == 0).TryGetValue(name, out var id) && !Inhalt(ordner, neu: true).TryGetValue(name, out id)) return null;
        // Für wahlfreien Zugriff und Länge zuerst ganz einlesen; manche Anbieter liefern nur eine Leitung.
        using var quelle = Anbieter.OpenInputStream(Adresse(id)) ?? throw new IOException("Datei nicht lesbar.");
        var ablage = new FileStream(Path.Combine(global::Android.App.Application.Context.CacheDir!.AbsolutePath, Path.GetRandomFileName()), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);
        try
        {
            Kopieren(quelle, ablage, abbruch);
            ablage.Position = 0;
            return (Stream?)ablage;
        }
        catch
        {
            ablage.Dispose();
            throw;
        }
    });

    public Task Schreiben(string pfad, Stream inhalt, CancellationToken abbruch = default) => Geschuetzt(() =>
    {
        var (ordner, name) = Teilen(pfad);
        var dateien = Inhalt(ordner, neu: ordner.Length == 0);
        if (!dateien.TryGetValue(name, out var id))
        {
            id = Anlegen(OrdnerId(ordner, anlegen: true)!, Binaer, name);
            Inhalt(ordner)[name] = id;
        }
        using var ziel = Anbieter.OpenOutputStream(Adresse(id), "wt") ?? throw new IOException("Datei nicht beschreibbar.");
        Kopieren(inhalt, ziel, abbruch);
        ziel.Flush();
        return true;
    });

    public Task Umbenennen(string pfad, string neuerName) => Geschuetzt(() =>
    {
        var (ordner, name) = Teilen(pfad);
        var dateien = Inhalt(ordner, neu: true);
        if (!dateien.TryGetValue(name, out var id)) throw new FileNotFoundException(pfad);
        // Ein vorhandenes Ziel würde Android nicht ersetzen, sondern „name (1)“ anlegen.
        if (dateien.TryGetValue(neuerName, out var alt)) DocumentsContract.DeleteDocument(Anbieter, Adresse(alt));
        try { DocumentsContract.RenameDocument(Anbieter, Adresse(id), neuerName); }
        catch (Java.Lang.UnsupportedOperationException)
        {
            // Manche Cloud-Anbieter können nicht umbenennen: kopieren und das Original erst danach löschen.
            var neu = Anlegen(OrdnerId(ordner)!, Binaer, neuerName);
            using (var quelle = Anbieter.OpenInputStream(Adresse(id))!)
            using (var ziel = Anbieter.OpenOutputStream(Adresse(neu), "wt")!)
                quelle.CopyTo(ziel);
            DocumentsContract.DeleteDocument(Anbieter, Adresse(id));
        }
        _bekannt.Remove(ordner);
        if (!Inhalt(ordner, neu: true).ContainsKey(neuerName)) throw new IOException("Umbenennen hat nicht gewirkt.");
        return true;
    });

    public Task Loeschen(string pfad) => Geschuetzt(() =>
    {
        var (ordner, name) = Teilen(pfad);
        if (Inhalt(ordner, neu: true).Remove(name, out var id)) DocumentsContract.DeleteDocument(Anbieter, Adresse(id));
        return true;
    });

    private static void Kopieren(Stream quelle, Stream ziel, CancellationToken abbruch)
    {
        var puffer = new byte[81920];
        for (int n; (n = quelle.Read(puffer, 0, puffer.Length)) > 0;)
        {
            abbruch.ThrowIfCancellationRequested();
            ziel.Write(puffer, 0, n);
        }
    }

    /// <summary>Android meldet Speicherfehler als Java-Ausnahmen. Der Abgleich kennt nur die von .NET.</summary>
    private static Task<T> Geschuetzt<T>(Func<T> aktion) => Task.Run(() =>
    {
        try { return aktion(); }
        catch (Java.Lang.SecurityException e) { throw new UnauthorizedAccessException("Kein Zugriff mehr auf den Ordner.", e); }
        catch (Exception e) when (e is Java.IO.IOException or Java.Lang.RuntimeException) { throw new IOException("Der Speicherort meldet einen Fehler.", e); }
    });

    private Uri Adresse(string id) => DocumentsContract.BuildDocumentUriUsingTree(_baum, id)!;

    private static (string Ordner, string Name) Teilen(string pfad)
    {
        var trenner = pfad.IndexOf('/');
        return trenner < 0 ? ("", pfad) : (pfad[..trenner], pfad[(trenner + 1)..]);
    }

    private string Anlegen(string ordner, string typ, string name) =>
        DocumentsContract.GetDocumentId(DocumentsContract.CreateDocument(Anbieter, Adresse(ordner), typ, name) ?? throw new IOException("Datei konnte nicht angelegt werden."))!;

    private string? OrdnerId(string ordner, bool anlegen = false)
    {
        if (ordner.Length == 0) return Wurzel;
        var gefunden = Kinder(Wurzel)!.Where(k => k.IstOrdner && k.Name == ordner).Select(k => k.Id).FirstOrDefault();
        return gefunden ?? (anlegen ? Anlegen(Wurzel, DocumentsContract.Document.MimeTypeDir!, ordner) : null);
    }

    private Dictionary<string, string> Inhalt(string ordner, bool neu = false)
    {
        // Belege werden zu mehreren gleichzeitig gelesen.
        lock (_bekannt)
        {
            if (!neu && _bekannt.TryGetValue(ordner, out var vorhanden)) return vorhanden;
            var dateien = new Dictionary<string, string>();
            if (OrdnerId(ordner) is { } id)
                foreach (var kind in Kinder(id)!.Where(k => !k.IstOrdner)) dateien.TryAdd(kind.Name, kind.Id);
            return _bekannt[ordner] = dateien;
        }
    }

    private List<(string Id, string Name, bool IstOrdner, long Groesse)>? Kinder(string ordner)
    {
        using ICursor? zeiger = Anbieter.Query(DocumentsContract.BuildChildDocumentsUriUsingTree(_baum, ordner)!,
            [DocumentsContract.Document.ColumnDocumentId, DocumentsContract.Document.ColumnDisplayName, DocumentsContract.Document.ColumnMimeType, DocumentsContract.Document.ColumnSize], (string?)null, null, null);
        if (zeiger is null) return null;
        var kinder = new List<(string, string, bool, long)>();
        while (zeiger.MoveToNext())
            if (zeiger.GetString(0) is { } id && zeiger.GetString(1) is { } name) kinder.Add((id, name, zeiger.GetString(2) == DocumentsContract.Document.MimeTypeDir, zeiger.IsNull(3) ? -1 : zeiger.GetLong(3)));
        return kinder;
    }
}

public sealed class AndroidOrdnerAnbieter : IOrdnerAnbieter
{
    public Task<ISpeicherort?> Oeffnen(string kennung) => Task.FromResult<ISpeicherort?>(new AndroidOrdner(kennung));
}
