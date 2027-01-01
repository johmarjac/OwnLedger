using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using OwnLedger.Application.Tresor;

namespace OwnLedger.Storage.OneDrive;

/// <summary>Ein Tresorordner im App-Ordner des Benutzers.</summary>
public sealed class OneDriveOrdner(OneDriveKonto konto, string ordner) : ISpeicherort
{
    /// <summary>Microsoft verlangt Vielfache von 320 KiB. Bis zu dieser Größe reicht ein einzelner Aufruf.</summary>
    internal const int Stueck = 16 * 320 * 1024;

    public string Name => "OneDrive, " + ordner;

    public async Task<bool> Erreichbar()
    {
        try
        {
            using var antwort = await konto.Senden(HttpMethod.Get, OneDriveKonto.Hauptadresse);
            OneDriveKonto.Pruefen(antwort);
            return true;
        }
        catch (IOException) { return false; }
    }

    public async Task<IReadOnlyList<string>> Auflisten(string unterordner) =>
        [.. (await konto.Kinder(Adresse(unterordner))).Where(k => !k.IstOrdner).Select(k => k.Name)];

    public async Task<IReadOnlyDictionary<string, long>> Groessen(string unterordner) =>
        (await konto.Kinder(Adresse(unterordner))).Where(k => !k.IstOrdner).DistinctBy(k => k.Name).ToDictionary(k => k.Name, k => k.Groesse);

    public async Task<Stream?> Lesen(string pfad)
    {
        var antwort = await konto.Senden(HttpMethod.Get, Adresse(pfad) + "/content");
        if (antwort.StatusCode is HttpStatusCode.Found or HttpStatusCode.Redirect or HttpStatusCode.TemporaryRedirect && antwort.Headers.Location is { } ziel)
        {
            antwort.Dispose();
            if (ziel.Scheme != Uri.UriSchemeHttps) throw new IOException("OneDrive hat unerwartet geantwortet.");
            antwort = await konto.Roh(() => new(HttpMethod.Get, ziel));
        }
        if (antwort.StatusCode == HttpStatusCode.NotFound)
        {
            antwort.Dispose();
            return null;
        }
        try
        {
            OneDriveKonto.Pruefen(antwort);
            return new Datenstrom(await antwort.Content.ReadAsStreamAsync(), antwort);
        }
        catch
        {
            antwort.Dispose();
            throw;
        }
    }

    public async Task Schreiben(string pfad, Stream inhalt)
    {
        var puffer = new byte[Stueck];
        var anzahl = await inhalt.ReadAtLeastAsync(puffer, Stueck, throwOnEndOfStream: false);
        if (anzahl == inhalt.Length)
        {
            using var antwort = await MitOrdner(pfad, () => konto.Senden(HttpMethod.Put, Adresse(pfad) + "/content", () => Bytes(puffer, anzahl)));
            OneDriveKonto.Pruefen(antwort);
            return;
        }

        using var beginn = await MitOrdner(pfad, () => konto.Senden(HttpMethod.Post, Adresse(pfad) + "/createUploadSession", () => JsonText("""{"item":{"@microsoft.graph.conflictBehavior":"replace"}}""")));
        OneDriveKonto.Pruefen(beginn);
        using var sitzung = await OneDriveKonto.Json(beginn);
        if (OneDriveKonto.Feld(sitzung, "uploadUrl") is not { } ziel || !ziel.StartsWith("https://", StringComparison.Ordinal)) throw new IOException("OneDrive hat unerwartet geantwortet.");
        long start = 0;
        while (anzahl > 0)
        {
            var (von, menge) = (start, anzahl);
            using var antwort = await konto.Roh(() =>
            {
                var stueck = Bytes(puffer, menge);
                stueck.Headers.ContentRange = new ContentRangeHeaderValue(von, von + menge - 1, inhalt.Length);
                return new(HttpMethod.Put, ziel) { Content = stueck };
            });
            OneDriveKonto.Pruefen(antwort);
            start += anzahl;
            anzahl = await inhalt.ReadAtLeastAsync(puffer, Stueck, throwOnEndOfStream: false);
        }
    }

    public async Task Umbenennen(string pfad, string neuerName)
    {
        if (await Versuch() == HttpStatusCode.Conflict)
        {
            // Falls OneDrive das Ziel nicht selbst ersetzt. Der Abgleich kommt mit der kurzen Lücke zurecht.
            await Loeschen(pfad.Contains('/') ? pfad[..(pfad.IndexOf('/') + 1)] + neuerName : neuerName);
            if (await Versuch() == HttpStatusCode.Conflict) throw new IOException("Umbenennen hat nicht gewirkt.");
        }

        async Task<HttpStatusCode> Versuch()
        {
            using var antwort = await konto.Senden(HttpMethod.Patch, Adresse(pfad), () => JsonText($$"""{"name":"{{JsonEncodedText.Encode(neuerName)}}","@microsoft.graph.conflictBehavior":"replace"}"""));
            if (antwort.StatusCode != HttpStatusCode.Conflict) OneDriveKonto.Pruefen(antwort);
            return antwort.StatusCode;
        }
    }

    public async Task Loeschen(string pfad)
    {
        using var antwort = await konto.Senden(HttpMethod.Delete, Adresse(pfad));
        if (antwort.StatusCode != HttpStatusCode.NotFound) OneDriveKonto.Pruefen(antwort);
    }

    /// <summary>Fehlende Ordner legt OneDrive beim Schreiben meist selbst an. Falls nicht, geschieht es hier, und der Aufruf läuft noch einmal.</summary>
    private async Task<HttpResponseMessage> MitOrdner(string pfad, Func<Task<HttpResponseMessage>> aufruf)
    {
        var antwort = await aufruf();
        if (antwort.StatusCode != HttpStatusCode.NotFound) return antwort;
        antwort.Dispose();
        await Anlegen(OneDriveKonto.Hauptadresse, ordner);
        if (pfad.IndexOf('/') is > 0 and var trenner) await Anlegen(Adresse(""), pfad[..trenner]);
        return await aufruf();

        async Task Anlegen(string wo, string name)
        {
            using var a = await konto.Senden(HttpMethod.Post, wo + "/children", () => JsonText($$"""{"name":"{{JsonEncodedText.Encode(name)}}","folder":{},"@microsoft.graph.conflictBehavior":"fail"}"""));
            if (a.StatusCode != HttpStatusCode.Conflict) OneDriveKonto.Pruefen(a);
        }
    }

    private string Adresse(string pfad) => OneDriveKonto.Adresse(pfad.Length == 0 ? ordner : ordner + "/" + pfad);

    private static ByteArrayContent Bytes(byte[] puffer, int anzahl) => new(puffer, 0, anzahl) { Headers = { ContentType = new("application/octet-stream") } };
    private static StringContent JsonText(string json) => new(json, Encoding.UTF8, "application/json");

    /// <summary>Gibt die Verbindung frei und bricht ab, wenn lange nichts mehr kommt. Sonst bliebe der Abgleich nach einem Funkloch hängen.</summary>
    private sealed class Datenstrom(Stream quelle, HttpResponseMessage antwort) : Stream
    {
        private static readonly TimeSpan Geduld = TimeSpan.FromSeconds(60);

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> puffer, CancellationToken abbruch = default)
        {
            using var frist = CancellationTokenSource.CreateLinkedTokenSource(abbruch);
            frist.CancelAfter(Geduld);
            try { return await quelle.ReadAsync(puffer, frist.Token); }
            catch (OperationCanceledException e) when (!abbruch.IsCancellationRequested) { throw new IOException("OneDrive antwortet nicht mehr.", e); }
            catch (HttpRequestException e) { throw new IOException("Die Verbindung zu OneDrive ist abgebrochen.", e); }
        }

        public override Task<int> ReadAsync(byte[] puffer, int start, int anzahl, CancellationToken abbruch) => ReadAsync(puffer.AsMemory(start, anzahl), abbruch).AsTask();
        public override int Read(byte[] puffer, int start, int anzahl) => quelle.Read(puffer, start, anzahl);
        public override void Flush() { }
        public override long Seek(long versatz, SeekOrigin von) => throw new NotSupportedException();
        public override void SetLength(long laenge) => throw new NotSupportedException();
        public override void Write(byte[] puffer, int start, int anzahl) => throw new NotSupportedException();

        protected override void Dispose(bool verwaltet)
        {
            if (verwaltet) { quelle.Dispose(); antwort.Dispose(); }
            base.Dispose(verwaltet);
        }
    }
}

/// <summary>Öffnet OneDrive oder, bei jeder anderen Kennung, einen Ordner des Geräts.</summary>
public sealed class Speicherorte(IOrdnerAnbieter ordner, OneDriveKonto konto) : ISpeicherortAnbieter
{
    public Task<ISpeicherort?> Oeffnen(string kennung) => kennung.StartsWith(OneDriveKonto.Vorsatz, StringComparison.Ordinal)
        ? Task.FromResult<ISpeicherort?>(new OneDriveOrdner(konto, kennung[OneDriveKonto.Vorsatz.Length..]))
        : ordner.Oeffnen(kennung);
}
