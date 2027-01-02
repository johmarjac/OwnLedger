using System.Net;
using OwnLedger.Application;

namespace OwnLedger.Storage.Cloud;

/// <summary>HTTP-Aufrufe an einen Anbieter. Wartet bei Überlastung und macht aus jeder Störung der Verbindung eine <see cref="IOException"/>.</summary>
internal sealed class Netz(string anbieter, Func<HttpMessageHandler>? eigenes, TimeProvider uhr) : IDisposable
{
    private const int Versuche = 4;

    private readonly Lazy<HttpClient> _netz = new(() => new HttpClient(eigenes?.Invoke() ?? new SocketsHttpHandler
    {
        // Ausdrücklich das Netzteil von .NET: Das von Android wirft eigene Ausnahmen und scheitert, sobald eine Antwort im Oberflächen-Thread geschlossen wird.
        // Weiterleitungen folgt nur, wer sie prüft, damit keine Anmeldung an einen anderen Server geht.
        AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(20), PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    }) { Timeout = Timeout.InfiniteTimeSpan });

    /// <param name="anfrage">Wird für jeden Versuch neu erzeugt.</param>
    public async Task<HttpResponseMessage> Senden(Func<HttpRequestMessage> anfrage, CancellationToken abbruch = default)
    {
        for (var versuch = 1; ; versuch++)
        {
            HttpResponseMessage antwort;
            var (art, rechner) = ("", "");
            using var frist = CancellationTokenSource.CreateLinkedTokenSource(abbruch);
            try
            {
                using var a = anfrage();
                (art, rechner) = (a.Method.Method, a.RequestUri!.Host);
                // Große Dateien dürfen auch über eine langsame Leitung (20 KB/s) hochgeladen werden.
                frist.CancelAfter(TimeSpan.FromMinutes(3) + TimeSpan.FromSeconds((a.Content?.Headers.ContentLength ?? 0) / 20_000.0));
                antwort = await _netz.Value.SendAsync(a, HttpCompletionOption.ResponseHeadersRead, frist.Token);
            }
            catch (HttpRequestException e) when (e.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError && versuch < 3)
            {
                // Direkt nach der Rückkehr aus dem Browser hat Android das Netz der App manchmal noch nicht wieder freigegeben.
                await Task.Delay(TimeSpan.FromSeconds(1), uhr, abbruch);
                continue;
            }
            catch (HttpRequestException e) when (e.HttpRequestError == HttpRequestError.SecureConnectionError)
            {
                Fehlerprotokoll.Fehler(anbieter + ", Verschlüsselung", e);
                throw new FachlicherFehler($"Die sichere Verbindung zu {rechner} ist gescheitert. Vermutlich ist das Zertifikat des Servers ungültig oder selbst erstellt.", e);
            }
            catch (HttpRequestException e)
            {
                Fehlerprotokoll.Fehler(anbieter + ", Verbindung", e);
                throw new IOException($"Keine Verbindung zu {anbieter}.", e);
            }
            catch (OperationCanceledException e) when (!abbruch.IsCancellationRequested) { throw new IOException(anbieter + " antwortet nicht.", e); }
            if (!antwort.IsSuccessStatusCode && antwort.StatusCode is not (HttpStatusCode.NotFound or HttpStatusCode.Found))
                Fehlerprotokoll.Vermerk($"{anbieter} antwortet {(int)antwort.StatusCode} auf {art} an {rechner}");
            if (versuch >= Versuche || antwort.StatusCode is not (HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout or HttpStatusCode.BadGateway)) return antwort;
            var warten = antwort.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(1 << versuch);
            antwort.Dispose();
            if (warten > TimeSpan.FromMinutes(1)) throw new IOException(anbieter + " ist überlastet. Bitte versuche es später noch einmal.");
            await Task.Delay(warten, uhr, abbruch);
        }
    }

    public async Task<byte[]> Inhalt(HttpResponseMessage antwort, CancellationToken abbruch = default)
    {
        await using var strom = await Strom(antwort, schliessen: false);
        using var puffer = new MemoryStream();
        await strom.CopyToAsync(puffer, abbruch);
        return puffer.ToArray();
    }

    public async Task<Stream> Strom(HttpResponseMessage antwort, bool schliessen = true) =>
        new Datenstrom(await antwort.Content.ReadAsStreamAsync(), anbieter, antwort.Content.Headers.ContentLength, _ => { if (schliessen) antwort.Dispose(); });

    public static HttpContent Hochladen(Stream inhalt, long von, long laenge) => new StreamContent(new Teilstrom(inhalt, von, laenge)) { Headers = { ContentType = new("application/octet-stream"), ContentLength = laenge } };

    /// <summary>Macht aus der Eingabe eine Adresse. Unverschlüsselt nur auf diesem Rechner, sonst läse jeder im Netz die Anmeldung mit.</summary>
    public static Uri Serveradresse(string eingabe)
    {
        eingabe = eingabe.Trim().TrimEnd('/');
        if (!eingabe.Contains("://", StringComparison.Ordinal)) eingabe = "https://" + eingabe;
        if (!Uri.TryCreate(eingabe, UriKind.Absolute, out var adresse) || adresse.Host.Length == 0 || adresse.UserInfo.Length > 0 || adresse.Query.Length > 0) throw new FachlicherFehler("Die Adresse des Servers ist ungültig.");
        return adresse.Scheme == Uri.UriSchemeHttps || (adresse.Scheme == Uri.UriSchemeHttp && adresse.IsLoopback) ? adresse
            : throw new FachlicherFehler("Der Server muss über https:// erreichbar sein. Sonst könnte jemand im Netz deine Anmeldung mitlesen.");
    }

    public void Dispose()
    {
        if (_netz.IsValueCreated) _netz.Value.Dispose();
    }
}
