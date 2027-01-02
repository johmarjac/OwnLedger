using System.Reflection;
using System.Globalization;
using System.Net;
using System.Text.Json;
using OwnLedger.Application;
using OwnLedger.Application.Tresor;

namespace OwnLedger.Storage.Cloud;

/// <summary>
/// Kennung, unter der OwnLedger bei Google registriert ist. Google verlangt auch von Apps auf PCs ein „Geheimnis“, behandelt es aber ausdrücklich nicht als eines.
/// Es kommt beim Bauen aus einer Datei außerhalb des Repos. Fehlt es, bietet die App Google Drive nicht an. Anleitung in docs/GoogleDrive.md.
/// </summary>
public sealed record GoogleZugang(string ClientId, string Geheimnis, Func<HttpMessageHandler>? Netz = null)
{
    public static GoogleZugang Registriert { get; } = Aus(typeof(GoogleZugang).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "GoogleClientschluessel")?.Value);

    internal static GoogleZugang Aus(string? geheimnis) => string.IsNullOrWhiteSpace(geheimnis)
        ? new("", "")
        : new("913514891879-ihm24pdngu9k389vtda5uvp0u4g7eft7.apps.googleusercontent.com", geheimnis);
}

/// <summary>Google Drive. Das Recht „drive.file“ zeigt OwnLedger nur Dateien, die es selbst angelegt hat.</summary>
public sealed class GoogleKonto(GoogleZugang zugang, IGeraet geraet, Datenordner ordner, TimeProvider uhr) : Browserkonto("google", "Google Drive", "Google", zugang.Netz, geraet, ordner, uhr)
{
    internal const string Api = "https://www.googleapis.com/drive/v3/files";
    internal const string Hochladen = "https://www.googleapis.com/upload/drive/v3/files";
    internal const string Ordnertyp = "application/vnd.google-apps.folder";
    private const string Hauptordner = "OwnLedger";
    private const string Recht = "https://www.googleapis.com/auth/drive.file";

    public override string Hinweis => "Melde dich bei Google an und erlaube den Zugriff. OwnLedger sieht nur die Dateien, die es selbst anlegt, und erfährt dein Passwort nicht. Sie liegen in deinem Google Drive im Ordner „OwnLedger“.";
    protected override string ClientId => zugang.ClientId;
    protected override string Anmeldestelle => "https://accounts.google.com/o/oauth2/v2/auth";
    protected override string Tokenstelle => "https://oauth2.googleapis.com/token";
    protected override (string, string)[] Anmeldeangaben => [("scope", Recht), ("access_type", "offline"), ("prompt", "consent select_account")];
    protected override (string, string)[] Tokenangaben => [("client_secret", zugang.Geheimnis)];

    public override async Task Anmelden(IReadOnlyDictionary<string, string>? eingaben, CancellationToken abbruch)
    {
        if (!Geraet.HatGoogleAnmeldung) { await base.Anmelden(eingaben, abbruch); return; }
        // Die Anmeldung verwaltet Android selbst. Gemerkt wird nur, welches Konto es ist.
        Merken(await Geraet.GoogleAnmelden(Recht, abbruch));
    }

    protected override async Task<string> Zugriff(string? abgelehnt, CancellationToken abbruch)
    {
        if (!Geraet.HatGoogleAnmeldung) return await base.Zugriff(abgelehnt, abbruch);
        return await Geraet.GoogleZugriff(Gemerkt(), Recht, abgelehnt, abbruch) ?? throw Abgelaufen();
    }

    internal sealed record Eintrag(string Id, string Name, bool IstOrdner, long Groesse, string Angelegt);

    /// <summary>Einträge eines Ordners, der älteste zuerst. Namen dürfen bei Google mehrfach vorkommen.</summary>
    /// <param name="name">Nur Einträge mit diesem Namen.</param>
    internal async Task<List<Eintrag>> Kinder(string ordnerId, string? name = null, CancellationToken abbruch = default)
    {
        static string Text(string s) => "'" + s.Replace("\\", "\\\\").Replace("'", "\\'") + "'";
        var suche = $"{Text(ordnerId)} in parents and trashed = false" + (name is null ? "" : $" and name = {Text(name)}");
        var (eintraege, seite) = (new List<Eintrag>(), (string?)null);
        do
        {
            using var antwort = await Senden(HttpMethod.Get, $"{Api}?q={Uri.EscapeDataString(suche)}&pageSize=1000&orderBy=createdTime&spaces=drive&fields=nextPageToken,files(id,name,mimeType,size,createdTime){(seite is null ? "" : "&pageToken=" + Uri.EscapeDataString(seite))}", null, abbruch);
            if (antwort.StatusCode == HttpStatusCode.NotFound) return [];
            await Pruefen(antwort);
            using var inhalt = await Json(antwort, abbruch) ?? throw new IOException("Google Drive hat unerwartet geantwortet.");
            foreach (var d in inhalt.RootElement.GetProperty("files").EnumerateArray())
                eintraege.Add(new(d.GetProperty("id").GetString()!, d.GetProperty("name").GetString()!, d.GetProperty("mimeType").GetString() == Ordnertyp,
                    d.TryGetProperty("size", out var g) && long.TryParse(g.GetString(), CultureInfo.InvariantCulture, out var bytes) ? bytes : -1, d.GetProperty("createdTime").GetString()!));
            seite = Feld(inhalt, "nextPageToken");
        } while (seite is not null);
        return eintraege;
    }

    /// <summary>Legen zwei Geräte denselben Ordner gleichzeitig an, gilt auf beiden der ältere.</summary>
    internal async Task<string?> OrdnerId(string elternId, string name, bool anlegen, CancellationToken abbruch)
    {
        if (await Suchen() is { } vorhanden) return vorhanden;
        if (!anlegen) return null;
        using var antwort = await Senden(HttpMethod.Post, Api + "?fields=id", () => JsonText($$"""{"name":"{{JsonEncodedText.Encode(name)}}","mimeType":"{{Ordnertyp}}","parents":["{{elternId}}"]}"""), abbruch);
        await Pruefen(antwort);
        using var neu = await Json(antwort, abbruch);
        return await Suchen() ?? Feld(neu, "id");

        async Task<string?> Suchen() => (await Kinder(elternId, name, abbruch)).FirstOrDefault(k => k.IstOrdner)?.Id;
    }

    internal Task<string?> HauptordnerId(bool anlegen, CancellationToken abbruch) => OrdnerId("root", Hauptordner, anlegen, abbruch);

    protected override async Task<IEnumerable<string>> Tresorordner() =>
        await HauptordnerId(anlegen: false, default) is { } id ? (await Kinder(id)).Where(k => k.IstOrdner).Select(k => k.Name).Distinct() : [];

    internal override ISpeicherort Ort(string tresorordner) => new GoogleOrdner(this, tresorordner);

    internal async Task Pruefen(HttpResponseMessage antwort)
    {
        if (antwort.IsSuccessStatusCode) return;
        using var inhalt = await Json(antwort);
        var grund = inhalt?.RootElement is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty("error", out var f) && f.ValueKind == JsonValueKind.Object && f.TryGetProperty("errors", out var liste) && liste.ValueKind == JsonValueKind.Array && liste.GetArrayLength() > 0
            && liste[0].TryGetProperty("reason", out var r) ? r.GetString() : null;
        Fehlerprotokoll.Vermerk("Google Drive meldet " + grund);
        throw (antwort.StatusCode, grund) switch
        {
            (_, "storageQuotaExceeded") => new FachlicherFehler("Dein Google Drive ist voll. Auf diesem Gerät ist alles gespeichert."),
            (_, "rateLimitExceeded" or "userRateLimitExceeded") => new IOException("Google Drive ist überlastet. Bitte versuche es später noch einmal."),
            (HttpStatusCode.Forbidden, _) => new FachlicherFehler("Google Drive verweigert den Zugriff. Bitte melde dich neu an und setze dabei den Haken beim Zugriff auf Google Drive."),
            var (code, _) => new IOException($"Google Drive meldet einen Fehler ({(int)code})."),
        };
    }
}

/// <summary>Dateien haben bei Google Kennungen statt Pfade. Gibt es einen Namen mehrfach, gilt die zuletzt angelegte Datei.</summary>
internal sealed class GoogleOrdner(GoogleKonto konto, string ordner) : ISpeicherort
{
    /// <summary>Google verlangt Vielfache von 256 KiB.</summary>
    internal const int Stueck = 32 * 256 * 1024;

    private readonly SemaphoreSlim _sperre = new(1, 1);
    private readonly Dictionary<string, string> _ordner = [];

    public string Name => "Google Drive, " + ordner;
    public int Gleichzeitig => 4;

    public async Task<bool> Erreichbar(CancellationToken abbruch = default)
    {
        try
        {
            using var antwort = await konto.Senden(HttpMethod.Get, GoogleKonto.Api + "?pageSize=1&fields=files(id)", null, abbruch);
            await konto.Pruefen(antwort);
            return true;
        }
        catch (IOException) { return false; }
    }

    public async Task<IReadOnlyDictionary<string, long>> Groessen(string unterordner, CancellationToken abbruch = default) =>
        await OrdnerId(unterordner, false, abbruch) is { } id ? (await konto.Kinder(id, null, abbruch)).Where(k => !k.IstOrdner).GroupBy(k => k.Name).ToDictionary(g => g.Key, g => g.Last().Groesse) : new Dictionary<string, long>();

    public async Task<Stream?> Lesen(string pfad, CancellationToken abbruch = default)
    {
        if ((await Finden(pfad, abbruch)).LastOrDefault() is not { } datei) return null;
        var antwort = await konto.Senden(HttpMethod.Get, $"{GoogleKonto.Api}/{datei.Id}?alt=media", null, abbruch);
        try
        {
            if (antwort.StatusCode == HttpStatusCode.NotFound)
            {
                antwort.Dispose();
                return null;
            }
            await konto.Pruefen(antwort);
            return await konto.Netz.Strom(antwort);
        }
        catch
        {
            antwort.Dispose();
            throw;
        }
    }

    /// <summary>Google zeigt eine Datei erst, wenn sie vollständig angekommen ist.</summary>
    public async Task Schreiben(string pfad, Stream inhalt, CancellationToken abbruch = default)
    {
        var (ordnerId, name) = (await OrdnerId(Oberordner(pfad), true, abbruch), pfad[(pfad.IndexOf('/') + 1)..]);
        var vorhanden = (await konto.Kinder(ordnerId!, name, abbruch)).LastOrDefault();
        var angaben = vorhanden is null ? $$"""{"name":"{{JsonEncodedText.Encode(name)}}","parents":["{{ordnerId}}"]}""" : "{}";
        using var beginn = await konto.Senden(vorhanden is null ? HttpMethod.Post : HttpMethod.Patch, $"{GoogleKonto.Hochladen}{(vorhanden is null ? "" : "/" + vorhanden.Id)}?uploadType=resumable&fields=id", () => Browserkonto.JsonText(angaben), abbruch);
        await konto.Pruefen(beginn);
        if (beginn.Headers.Location is not { Scheme: "https" } ziel) throw new IOException("Google Drive hat unerwartet geantwortet.");
        long start = 0;
        do
        {
            var (von, menge) = (start, Math.Min(Stueck, inhalt.Length - start));
            using var antwort = await konto.Netz.Senden(() =>
            {
                var stueck = Netz.Hochladen(inhalt, von, menge);
                if (menge > 0) stueck.Headers.ContentRange = new(von, von + menge - 1, inhalt.Length);
                return new(HttpMethod.Put, ziel) { Content = stueck };
            }, abbruch);
            // 308 heißt hier: Stück angekommen, weiter.
            if (antwort.StatusCode != HttpStatusCode.PermanentRedirect) await konto.Pruefen(antwort);
            else if (von + menge >= inhalt.Length || antwort.Headers.TryGetValues("Range", out var bereich) && bereich.First() != $"bytes=0-{von + menge - 1}") throw new IOException("Google Drive hat nicht alles angenommen.");
            start += menge;
        } while (start < inhalt.Length);
    }

    /// <summary>Erst bekommt die neue Datei den Namen, dann verschwinden ältere gleichen Namens. So fehlt das Ziel nie. Jüngere stammen von einem anderen Gerät und bleiben.</summary>
    public async Task Umbenennen(string pfad, string neuerName)
    {
        var neu = (await Finden(pfad, default)).LastOrDefault() ?? throw new FileNotFoundException(pfad);
        using (var antwort = await konto.Senden(HttpMethod.Patch, $"{GoogleKonto.Api}/{neu.Id}?fields=id", () => Browserkonto.JsonText($$"""{"name":"{{JsonEncodedText.Encode(neuerName)}}"}""")))
            await konto.Pruefen(antwort);
        foreach (var alt in (await Finden(pfad.Contains('/') ? pfad[..(pfad.IndexOf('/') + 1)] + neuerName : neuerName, default)).TakeWhile(d => d.Id != neu.Id).Where(d => string.CompareOrdinal(d.Angelegt, neu.Angelegt) <= 0))
            await Entfernen(alt.Id);
    }

    public async Task Loeschen(string pfad)
    {
        foreach (var datei in await Finden(pfad, default)) await Entfernen(datei.Id);
    }

    private async Task Entfernen(string id)
    {
        using var antwort = await konto.Senden(HttpMethod.Delete, $"{GoogleKonto.Api}/{id}");
        if (antwort.StatusCode != HttpStatusCode.NotFound) await konto.Pruefen(antwort);
    }

    private async Task<IEnumerable<GoogleKonto.Eintrag>> Finden(string pfad, CancellationToken abbruch) =>
        await OrdnerId(Oberordner(pfad), false, abbruch) is { } id ? (await konto.Kinder(id, pfad[(pfad.IndexOf('/') + 1)..], abbruch)).Where(k => !k.IstOrdner) : [];

    private static string Oberordner(string pfad) => pfad.Contains('/') ? pfad[..pfad.IndexOf('/')] : "";

    private async Task<string?> OrdnerId(string unterordner, bool anlegen, CancellationToken abbruch)
    {
        // Einer nach dem anderen, sonst entstünden beim gleichzeitigen Hochladen mehrere Ordner.
        await _sperre.WaitAsync(abbruch);
        try
        {
            if (_ordner.TryGetValue(unterordner, out var bekannt)) return bekannt;
            if (!_ordner.TryGetValue("", out var id))
            {
                if (await konto.HauptordnerId(anlegen, abbruch) is not { } haupt || await konto.OrdnerId(haupt, ordner, anlegen, abbruch) is not { } tresor) return null;
                id = _ordner[""] = tresor;
            }
            if (unterordner.Length == 0) return id;
            if (await konto.OrdnerId(id, unterordner, anlegen, abbruch) is not { } unter) return null;
            return _ordner[unterordner] = unter;
        }
        finally { _sperre.Release(); }
    }
}
