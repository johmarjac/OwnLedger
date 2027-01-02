using System.Security.Cryptography;
using OwnLedger.Application.Tresor;

namespace OwnLedger.Storage.Tests;

/// <summary>Was jeder Speicherort können muss, gleich bei welchem Anbieter.</summary>
internal static class Ortspruefung
{
    private static CancellationToken Ende => TestContext.Current.CancellationToken;

    public static async Task Alles(ISpeicherort ort, params int[] groessen)
    {
        Assert.True(await ort.Erreichbar(Ende));
        Assert.Empty(await ort.Groessen("belege", Ende));
        Assert.Null(await ort.Lesen("fehlt", Ende));
        Assert.Null(await ort.Lesen("belege/fehlt", Ende));
        foreach (var groesse in new[] { 0, 10, 300_000 }.Concat(groessen))
        {
            var daten = RandomNumberGenerator.GetBytes(groesse);
            await ort.Schreiben("belege/x.teil", new MemoryStream(daten), Ende);
            Assert.Equal(daten, await Lesen(ort, "belege/x.teil"));
            Assert.Equal(groesse, (await ort.Groessen("belege", Ende))["x.teil"]);
        }
        await ort.Schreiben("belege/ziel", new MemoryStream([2, 2]), Ende);
        await ort.Schreiben("belege/neu", new MemoryStream([1]), Ende);
        await ort.Umbenennen("belege/neu", "ziel");
        Assert.Equal([1], await Lesen(ort, "belege/ziel"));
        Assert.Equal(["x.teil", "ziel"], (await ort.Groessen("belege", Ende)).Keys.Order());
        await ort.Schreiben("haupt.neu", new MemoryStream([3]), Ende);
        await ort.Umbenennen("haupt.neu", "haupt");
        Assert.Equal(["haupt"], (await ort.Groessen("", Ende)).Keys);

        await Task.WhenAll(Enumerable.Range(0, 6).Select(i => ort.Schreiben("viele/" + i, new MemoryStream([(byte)i]), Ende)));
        Assert.Equal(6, (await ort.Groessen("viele", Ende)).Count);
        Assert.Equal([5], await Lesen(ort, "viele/5"));

        // Ein abgebrochener Aufruf hinterlässt nichts Halbes unter dem endgültigen Namen, und danach geht alles weiter.
        using (var abbruch = new CancellationTokenSource())
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ort.Schreiben("belege/halb.teil", new Abbrechend(3_000_000, 1_000_000, abbruch), abbruch.Token));
        await using (var angelesen = await ort.Lesen("belege/x.teil", Ende)) await angelesen!.ReadAtLeastAsync(new byte[1], 1, false, Ende);
        Assert.Equal([1], await Lesen(ort, "belege/ziel"));

        await ort.Loeschen("belege/ziel");
        await ort.Loeschen("belege/ziel");
        Assert.Null(await ort.Lesen("belege/ziel", Ende));
    }

    private static async Task<byte[]> Lesen(ISpeicherort ort, string pfad)
    {
        await using var quelle = await ort.Lesen(pfad, Ende) ?? throw new FileNotFoundException(pfad);
        var ziel = new MemoryStream();
        await quelle.CopyToAsync(ziel, Ende);
        return ziel.ToArray();
    }

    /// <summary>Bricht ab, sobald ein Teil gelesen ist.</summary>
    private sealed class Abbrechend(int laenge, int grenze, CancellationTokenSource abbruch) : MemoryStream(new byte[laenge])
    {
        public override int Read(byte[] puffer, int ab, int anzahl) { Pruefen(); return base.Read(puffer, ab, anzahl); }
        public override int Read(Span<byte> puffer) { Pruefen(); return base.Read(puffer); }
        public override Task<int> ReadAsync(byte[] puffer, int ab, int anzahl, CancellationToken token) { Pruefen(); return base.ReadAsync(puffer, ab, anzahl, token); }
        public override ValueTask<int> ReadAsync(Memory<byte> puffer, CancellationToken token = default) { Pruefen(); return base.ReadAsync(puffer, token); }
        private void Pruefen() { if (Position >= grenze) abbruch.Cancel(); }
    }
}
