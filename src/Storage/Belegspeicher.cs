using System.Collections.Concurrent;
using System.Security.Cryptography;
using OwnLedger.Application;
using OwnLedger.Application.Tresor;
using OwnLedger.Storage.Cloud;

namespace OwnLedger.Storage;

/// <summary>Belege liegen auf dem Gerät oder werden beim ersten Lesen vom Speicherort geholt. Das Änderungsdatum der Datei ist der Zeitpunkt der letzten Nutzung.</summary>
public sealed class Belegspeicher(IVerschluesselung verschluesselung, TimeProvider? uhr = null) : IBelegspeicher
{
    private readonly ConcurrentDictionary<Guid, Lazy<Task<bool>>> _unterwegs = [];
    private readonly TimeProvider _uhr = uhr ?? TimeProvider.System;
    private string? _ordner;
    private byte[]? _schluessel;
    private Func<Task<ISpeicherort?>>? _quelle;
    private Action<Guid>? _geholt;

    /// <param name="quelle">Öffnet den Speicherort des Tresors, null ohne einen.</param>
    /// <param name="geholt">Erfährt von jedem Beleg, der vom Speicherort kam.</param>
    internal void Binden(string ordner, Datenschluessel schluessel, Func<Task<ISpeicherort?>> quelle, Action<Guid> geholt)
    {
        Directory.CreateDirectory(ordner);
        foreach (var rest in Directory.GetFiles(ordner, "*.neu")) File.Delete(rest);
        (_ordner, _schluessel, _quelle, _geholt) = (ordner, schluessel.Ableiten("beleg"), quelle, geholt);
    }

    internal void Loesen()
    {
        if (_schluessel is not null) CryptographicOperations.ZeroMemory(_schluessel);
        (_ordner, _schluessel, _quelle, _geholt) = (null, null, null, null);
    }

    public Belegablage Ablegen(byte[] original)
    {
        if (original.Length == 0) throw new FachlicherFehler("Die Datei ist leer.");
        var id = Guid.NewGuid();
        var pfad = Pfad(id);
        Dateien.Ersetzen(pfad, verschluesselung.Verschluesseln(original, Schluessel, id.ToByteArray()));
        Benutzt(pfad);
        return new(id, Convert.ToHexString(SHA256.HashData(original)), original.Length);
    }

    public bool Vorhanden(Guid id) => File.Exists(Pfad(id));

    public byte[] Lesen(Guid id, string pruefsumme)
    {
        if (!Vorhanden(id) && !JetztHolen(id)) throw new BelegFehltException();
        Benutzt(Pfad(id));
        return VomGeraet(id, pruefsumme);
    }

    private byte[] VomGeraet(Guid id, string pruefsumme)
    {
        var pfad = Pfad(id);
        if (!File.Exists(pfad)) throw new BelegFehltException();
        var klar = verschluesselung.Entschluesseln(File.ReadAllBytes(pfad), Schluessel, id.ToByteArray());
        return klar is not null && Convert.ToHexString(SHA256.HashData(klar)) == pruefsumme ? klar : throw new BelegBeschaedigtException();
    }

    /// <summary>Für Aufrufer, die den Inhalt sofort brauchen. Im eigenen Faden, damit nichts auf die Oberfläche wartet.</summary>
    private bool JetztHolen(Guid id)
    {
        try { return Task.Run(() => Holen(id)).GetAwaiter().GetResult(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new FachlicherFehler("Dieser Beleg liegt nicht auf dem Gerät und lässt sich gerade nicht laden. Bitte prüfe deine Internetverbindung.", e);
        }
    }

    /// <summary>Holt einen fehlenden Beleg. Falsch, wenn es ihn am Speicherort nicht gibt. Wollen mehrere denselben, wird er nur einmal geladen.</summary>
    internal async Task<bool> Holen(Guid id, ISpeicherort? ort = null, Uebertragung? uebertragung = null)
    {
        uebertragung ??= new();
        while (!Vorhanden(id))
        {
            uebertragung.Abbruch.ThrowIfCancellationRequested();
            var auftrag = _unterwegs.GetOrAdd(id, _ => new(() => Laden(id, ort, uebertragung)));
            try { return await auftrag.Value; }
            // Abgebrochen hat ein anderer, der denselben Beleg wollte.
            catch (OperationCanceledException) when (!uebertragung.Abbruch.IsCancellationRequested) { }
            finally { _unterwegs.TryRemove(new(id, auftrag)); }
        }
        return true;
    }

    private async Task<bool> Laden(Guid id, ISpeicherort? ort, Uebertragung uebertragung)
    {
        // Wird unterdessen gesperrt, darf der Schlüssel hier nicht mitten im Prüfen verschwinden.
        var (pfad, schluessel, geholt) = (Pfad(id), (byte[])Schluessel.Clone(), _geholt);
        var zwischen = $"{pfad}.{Guid.NewGuid():N}.neu";
        try
        {
            ort ??= _quelle is { } quelle ? await quelle() : null;
            if (ort is null || await ort.Lesen("belege/" + Dateien.Belegname(id), uebertragung.Abbruch) is not { } inhalt) return false;
            using var puffer = new MemoryStream();
            await using (inhalt) await new Zaehlstrom(inhalt, uebertragung).CopyToAsync(puffer, uebertragung.Abbruch);
            var bytes = puffer.ToArray();
            // Eine halb übertragene Datei soll nicht liegen bleiben, beim nächsten Mal ist sie vielleicht vollständig.
            if (verschluesselung.Entschluesseln(bytes, schluessel, id.ToByteArray()) is null) throw new BelegBeschaedigtException();
            await File.WriteAllBytesAsync(zwischen, bytes);
            File.Move(zwischen, pfad, overwrite: true);
            Benutzt(pfad);
            geholt?.Invoke(id);
            return true;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(schluessel);
            if (File.Exists(zwischen)) File.Delete(zwischen);
        }
    }

    public Belegpruefung Pruefen(IReadOnlyDictionary<Guid, string> erwartet)
    {
        List<Guid> fehlend = [], beschaedigt = [];
        foreach (var (id, summe) in erwartet)
            try { VomGeraet(id, summe); }
            catch (BelegFehltException) { fehlend.Add(id); }
            catch (BelegBeschaedigtException) { beschaedigt.Add(id); }
        var verwaist = Dateien.Belege(Ordner).Where(id => !erwartet.ContainsKey(id)).ToList();
        return new(fehlend, beschaedigt, verwaist);
    }

    public void Loeschen(Guid id) => File.Delete(Pfad(id));

    private void Benutzt(string pfad)
    {
        try { File.SetLastWriteTimeUtc(pfad, _uhr.GetUtcNow().UtcDateTime); }
        // Dann gilt der Beleg eben als länger nicht benutzt. Gelöscht wird nur, was sich wieder holen lässt.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private string Ordner => _ordner ?? throw new InvalidOperationException("Der Tresor ist gesperrt.");
    private byte[] Schluessel => _schluessel ?? throw new InvalidOperationException("Der Tresor ist gesperrt.");
    private string Pfad(Guid id) => Path.Combine(Ordner, Dateien.Belegname(id));
}
