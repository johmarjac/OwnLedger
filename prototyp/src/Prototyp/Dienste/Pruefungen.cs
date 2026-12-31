using System.Security.Cryptography;
using Avalonia.Platform.Storage;
using Microsoft.Data.Sqlite;

namespace Prototyp.Dienste;

/// <summary>Automatische Prüfungen. Jede wirft bei Misserfolg und liefert sonst eine Kurzbeschreibung.</summary>
public static class Pruefungen
{
    public static string FalscherSchluessel(string pfad)
    {
        try { new Datenbank(pfad, new byte[32]).Alle(); }
        catch (SqliteException) { return "falscher Schlüssel abgewiesen"; }
        throw new InvalidOperationException("Datenbank ließ sich mit falschem Schlüssel öffnen.");
    }

    public static string KeinKlartext(string pfad)
    {
        var inhalt = File.ReadAllBytes(pfad).AsSpan();
        if (inhalt.IndexOf("Testbuchung"u8) >= 0 || inhalt.IndexOf("SQLite format"u8) >= 0)
            throw new InvalidOperationException("Klartext in der Datenbankdatei gefunden.");
        return $"kein Klartext in {inhalt.Length / 1024} KB";
    }

    /// <summary>Schreibt, liest, überschreibt kürzer, vergleicht und räumt auf.</summary>
    public static async Task<string> OrdnerAsync(IStorageFolder ordner)
    {
        var name = $"prototyp-test-{Guid.NewGuid():N}.bin";
        var datei = await ordner.CreateFileAsync(name) ?? throw new IOException("Datei konnte nicht angelegt werden.");
        try
        {
            // Der zweite Inhalt ist kürzer: manche Anbieter lassen sonst alte Restdaten stehen.
            foreach (var groesse in new[] { 2_000_000, 1_000 })
            {
                var soll = RandomNumberGenerator.GetBytes(groesse);
                await using (var s = await datei.OpenWriteAsync()) await s.WriteAsync(soll);
                using var puffer = new MemoryStream();
                await using (var s = await datei.OpenReadAsync()) await s.CopyToAsync(puffer);
                if (!puffer.ToArray().AsSpan().SequenceEqual(soll))
                    throw new IOException($"Inhalt weicht ab: {groesse} Bytes geschrieben, {puffer.Length} gelesen.");
            }
            var gefunden = false;
            await foreach (var eintrag in ordner.GetItemsAsync()) gefunden |= eintrag.Name == name;
            if (!gefunden) throw new IOException("Datei fehlt in der Ordnerliste.");
        }
        finally { await datei.DeleteAsync(); }
        return "schreiben, lesen, überschreiben, auflisten und löschen in Ordnung";
    }
}
