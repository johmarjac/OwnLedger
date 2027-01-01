using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using OwnLedger.Application;
using OwnLedger.Application.Tresor;

namespace OwnLedger.Storage;

/// <summary>
/// Ein vollständiger Stand in einer Datei (buch.dbx, Sicherungen).
/// Aufbau: Kennung 8 | Version 1 | Länge 4 + Schlüsselkopf | Länge 4 + Stand als JSON | SHA-256 der Datenbank 32 | HMAC-SHA256 32 | Datenbank.
/// Der HMAC schützt alles davor. Ohne Schlüssel ist nur lesbar, wann und auf welchem Gerät der Stand entstand.
/// </summary>
internal sealed record Standdatei(byte[] Kopf, Stand Stand, byte[] Datenbanksumme, byte[] Siegel)
{
    private const byte Version = 1;
    private static ReadOnlySpan<byte> Kennung => "OWNLEDGB"u8;

    public static void Schreiben(string ziel, byte[] kopf, Stand stand, string datenbank, Datenschluessel schluessel)
    {
        using var quelle = File.OpenRead(datenbank);
        var summe = SHA256.HashData(quelle);
        var anfang = Anfang(kopf, stand, summe);
        quelle.Position = 0;
        using var datei = new FileStream(ziel, FileMode.Create, FileAccess.Write);
        datei.Write(anfang);
        datei.Write(Versiegeln(anfang, schluessel));
        quelle.CopyTo(datei);
        datei.Flush(flushToDisk: true);
    }

    /// <summary>Liest den Anfang. Liefert null, wenn die Datei kein vollständiger Kopf ist.</summary>
    public static async Task<Standdatei?> AnfangLesen(Stream quelle)
    {
        try
        {
            var fest = new byte[9];
            await quelle.ReadExactlyAsync(fest);
            if (!fest.AsSpan(0, 8).SequenceEqual(Kennung)) return null;
            if (fest[8] != Version) throw new FachlicherFehler("Der Stand stammt aus einer neueren Version von OwnLedger. Bitte aktualisiere die App.");
            var kopf = await Block(quelle);
            var stand = JsonSerializer.Deserialize(await Block(quelle), StandJson.Default.Stand);
            var rest = new byte[64];
            await quelle.ReadExactlyAsync(rest);
            return stand is null ? null : new(kopf, stand, rest[..32], rest[32..]);
        }
        catch (Exception e) when (e is EndOfStreamException or JsonException or InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>Liest eine Datei ganz und schreibt die Datenbank nach <paramref name="datenbank"/>. Null, wenn sie unvollständig oder beschädigt ist.</summary>
    public static async Task<Standdatei?> Lesen(string datei, string? datenbank = null)
    {
        await using var quelle = File.OpenRead(datei);
        if (await AnfangLesen(quelle) is not { } anfang) return null;
        var start = quelle.Position;
        if (!(await SHA256.HashDataAsync(quelle)).AsSpan().SequenceEqual(anfang.Datenbanksumme)) return null;
        if (datenbank is not null)
        {
            quelle.Position = start;
            await using var ziel = new FileStream(datenbank, FileMode.Create, FileAccess.Write);
            await quelle.CopyToAsync(ziel);
            ziel.Flush(flushToDisk: true);
        }
        return anfang;
    }

    /// <summary>Prüft, dass der Stand mit dem Schlüssel dieses Tresors geschrieben wurde.</summary>
    public bool GehoertZu(Datenschluessel schluessel) =>
        CryptographicOperations.FixedTimeEquals(Versiegeln(Anfang(Kopf, Stand, Datenbanksumme), schluessel), Siegel);

    private static byte[] Anfang(byte[] kopf, Stand stand, byte[] summe)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(stand, StandJson.Default.Stand);
        return [.. Kennung, Version, .. Laenge(kopf), .. kopf, .. Laenge(json), .. json, .. summe];
    }

    private static byte[] Versiegeln(byte[] anfang, Datenschluessel schluessel)
    {
        var mac = schluessel.Ableiten("stand");
        try { return HMACSHA256.HashData(mac, anfang); }
        finally { CryptographicOperations.ZeroMemory(mac); }
    }

    private static byte[] Laenge(byte[] block)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, block.Length);
        return bytes;
    }

    private static async Task<byte[]> Block(Stream quelle)
    {
        var laenge = new byte[4];
        await quelle.ReadExactlyAsync(laenge);
        var anzahl = BinaryPrimitives.ReadInt32LittleEndian(laenge);
        if (anzahl is < 0 or > 64 * 1024) throw new InvalidDataException();
        var block = new byte[anzahl];
        await quelle.ReadExactlyAsync(block);
        return block;
    }
}

/// <summary>Verwaltungsdaten eines Tresors auf diesem Gerät, unverschlüsselt.</summary>
internal sealed record Lokalstand(string Name)
{
    public string? Speicherort { get; init; }

    /// <summary>Stand am Speicherort, auf dem die lokale Arbeitskopie beruht.</summary>
    public Stand? Grundlage { get; init; }

    /// <summary>Prüfsumme der Arbeitskopie beim letzten Abgleich. Weicht sie ab, gibt es eigene Änderungen.</summary>
    public string? Grundlagensumme { get; init; }

    /// <summary>Kennung eines begonnenen Hochladens. Lag es am Ende doch am Ziel, ist es kein fremder Stand.</summary>
    public Guid? Versuch { get; init; }
    public string? Versuchssumme { get; init; }
    public DateTimeOffset? LetzterAbgleich { get; init; }

    /// <summary>Wann zuletzt verglichen wurde, welche Belege am Speicherort liegen.</summary>
    public DateTimeOffset? BelegeVerglichen { get; init; }
}

[JsonSourceGenerationOptions(WriteIndented = false)]
[JsonSerializable(typeof(Stand))]
[JsonSerializable(typeof(Lokalstand))]
internal sealed partial class StandJson : JsonSerializerContext;
