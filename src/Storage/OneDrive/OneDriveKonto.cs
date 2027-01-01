using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OwnLedger.Application;
using OwnLedger.Application.Tresor;

namespace OwnLedger.Storage.OneDrive;

/// <summary>Anmeldung (OAuth 2.0 mit PKCE) und Aufrufe von Microsoft Graph. Das Anmeldetoken liegt vom Betriebssystem geschützt auf dem Gerät.</summary>
public sealed class OneDriveKonto : IOneDrive, IDisposable
{
    internal const string Vorsatz = "onedrive:";
    private const string Anmeldestelle = "https://login.microsoftonline.com/common/oauth2/v2.0/";
    private const string Wurzel = "https://graph.microsoft.com/v1.0/me/drive/special/approot";
    private const string Rechte = "Files.ReadWrite.AppFolder offline_access";
    private const int Versuche = 4;

    private readonly OneDriveZugang _zugang;
    private readonly IGeraet _geraet;
    private readonly TimeProvider _uhr;
    private readonly string _ablage;
    private readonly Lazy<HttpClient> _netz;
    private readonly SemaphoreSlim _anmeldung = new(1, 1);
    private (string Token, DateTimeOffset Bis)? _zugriff;

    public OneDriveKonto(OneDriveZugang zugang, IGeraet geraet, Datenordner ordner, TimeProvider uhr)
    {
        (_zugang, _geraet, _uhr, _ablage) = (zugang, geraet, uhr, Path.Combine(ordner.Pfad, "onedrive.bin"));
        // Weiterleitungen folgt Senden selbst, damit das Token nie an einen anderen Server geht.
        _netz = new(() => new HttpClient(zugang.Netz?.Invoke() ?? new SocketsHttpHandler
        {
            // Ausdrücklich das Netzteil von .NET: Das von Android wirft eigene Ausnahmen und scheitert, sobald eine Antwort im Oberflächen-Thread geschlossen wird.
            AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(20), PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        }) { Timeout = TimeSpan.FromMinutes(3) });
    }

    public bool Verfuegbar => _zugang.ClientId.Length > 0 && _geraet.KannAnmelden;
    public bool Angemeldet => File.Exists(_ablage);
    public bool AnmeldungAbgelaufen { get; private set; }

    // ---------------------------------------------------------------- Anmeldung

    public async Task Anmelden(CancellationToken abbruch)
    {
        if (!Verfuegbar) throw new FachlicherFehler("OneDrive ist in dieser Version nicht verfügbar.");
        var pruefwert = Zufall();
        var zustand = Zufall();
        var rueckadresse = "";
        Fehlerprotokoll.Vermerk("Anmeldung bei OneDrive beginnt");
        var antwort = await _geraet.ImBrowserAnmelden(adresse =>
        {
            rueckadresse = adresse;
            return new(Anmeldestelle + "authorize?" + Formular(
                ("client_id", _zugang.ClientId), ("response_type", "code"), ("redirect_uri", adresse), ("response_mode", "query"), ("scope", Rechte), ("state", zustand),
                ("code_challenge", Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(pruefwert)))), ("code_challenge_method", "S256"), ("prompt", "select_account")));
        }, abbruch);

        var werte = antwort.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Select(t => t.Split('=', 2))
            .GroupBy(t => t[0]).ToDictionary(g => g.Key, g => Uri.UnescapeDataString((g.First().ElementAtOrDefault(1) ?? "").Replace('+', ' ')));
        if (werte.GetValueOrDefault("state") != zustand) throw new FachlicherFehler("Die Antwort der Anmeldung passt nicht zu dieser App. Bitte versuche es noch einmal.");
        Fehlerprotokoll.Vermerk($"Zurück aus dem Browser: {(werte.ContainsKey("code") ? "angemeldet" : werte.GetValueOrDefault("error"))} {werte.GetValueOrDefault("error_description")?.Split(':')[0]}".TrimEnd());
        if (werte.GetValueOrDefault("error") is { } fehler)
            throw fehler == "access_denied" ? new OperationCanceledException() : new FachlicherFehler($"Microsoft hat die Anmeldung abgelehnt ({fehler}).");
        if (werte.GetValueOrDefault("code") is not { Length: > 0 } code) throw new FachlicherFehler("Die Anmeldung wurde nicht abgeschlossen.");

        await _anmeldung.WaitAsync(abbruch);
        try
        {
            await TokenHolen(abbruch, ("grant_type", "authorization_code"), ("code", code), ("redirect_uri", rueckadresse), ("code_verifier", pruefwert));
        }
        catch (IOException e) { throw new FachlicherFehler("Microsoft ist gerade nicht erreichbar. Bitte prüfe deine Internetverbindung.", e); }
        finally { _anmeldung.Release(); }
    }

    public void Abmelden()
    {
        (_zugriff, AnmeldungAbgelaufen) = (null, false);
        File.Delete(_ablage);
    }

    private async Task<string> Zugriff(bool neu, CancellationToken abbruch = default)
    {
        await _anmeldung.WaitAsync(abbruch);
        try
        {
            if (!neu && _zugriff is { } z && z.Bis > _uhr.GetUtcNow()) return z.Token;
            if (!Angemeldet) throw Abgelaufen();
            string erneuerung;
            try { erneuerung = Encoding.UTF8.GetString(_geraet.Entschuetzen(await File.ReadAllBytesAsync(_ablage, abbruch))); }
            catch (CryptographicException) { throw Abgelaufen(); }
            return await TokenHolen(abbruch, ("grant_type", "refresh_token"), ("refresh_token", erneuerung));
        }
        finally { _anmeldung.Release(); }
    }

    private async Task<string> TokenHolen(CancellationToken abbruch, params (string, string)[] felder)
    {
        using var antwort = await Roh(() => new(HttpMethod.Post, Anmeldestelle + "token")
        {
            Content = new StringContent(Formular([("client_id", _zugang.ClientId), ("scope", Rechte), .. felder]), Encoding.UTF8, "application/x-www-form-urlencoded"),
        }, abbruch);
        using var inhalt = await Json(antwort);
        if (!antwort.IsSuccessStatusCode)
        {
            var fehler = Feld(inhalt, "error");
            // Die Beschreibung beginnt mit der Fehlernummer von Microsoft, dahinter können Kontodaten stehen.
            Fehlerprotokoll.Vermerk($"Anmeldung abgelehnt: {fehler} {Feld(inhalt, "error_description")?.Split(':')[0]}");
            // Die Ablage bleibt: Nur eine neue Anmeldung oder Abmelden ersetzt sie.
            if (fehler is "invalid_grant" or "interaction_required" or "consent_required") throw Abgelaufen();
            throw new FachlicherFehler($"Microsoft hat die Anmeldung abgelehnt ({fehler ?? ((int)antwort.StatusCode).ToString()}).");
        }
        var zugriff = Feld(inhalt, "access_token") ?? throw new FachlicherFehler("Microsoft hat unerwartet geantwortet.");
        if (Feld(inhalt, "refresh_token") is { } erneuerung) Dateien.Ersetzen(_ablage, _geraet.Schuetzen(Encoding.UTF8.GetBytes(erneuerung)));
        var dauer = inhalt!.RootElement.TryGetProperty("expires_in", out var d) && d.TryGetInt32(out var s) ? s : 300;
        AnmeldungAbgelaufen = false;
        _zugriff = (zugriff, _uhr.GetUtcNow().AddSeconds(Math.Max(0, dauer - 120)));
        return zugriff;
    }

    private FachlicherFehler Abgelaufen()
    {
        AnmeldungAbgelaufen = true;
        return new("Die Anmeldung bei OneDrive ist abgelaufen. Bitte melde dich in den Einstellungen neu an. Auf diesem Gerät ist alles gespeichert.");
    }

    // ---------------------------------------------------------------- Ordner

    public async Task<IReadOnlyList<string>> Ordner()
    {
        try { return [.. (await Kinder(Wurzel)).Where(k => k.IstOrdner).Select(k => k.Name).Order(StringComparer.CurrentCultureIgnoreCase)]; }
        catch (IOException e) { throw new FachlicherFehler("OneDrive ist gerade nicht erreichbar. Bitte prüfe deine Internetverbindung.", e); }
    }

    public async Task<string> OrdnerFuer(Tresoreintrag tresor)
    {
        // Das Kürzel findet den Ordner auch nach einem Umbenennen wieder und trennt gleichnamige Tresore.
        var kuerzel = $" ({tresor.Id.ToString("N")[..8]})";
        if ((await Ordner()).FirstOrDefault(o => o.EndsWith(kuerzel, StringComparison.Ordinal)) is { } vorhanden) return vorhanden;
        var name = new string([.. tresor.Name.Select(z => char.IsLetterOrDigit(z) || z is ' ' or '-' or '_' ? z : ' ')]).Trim();
        return (name.Length > 60 ? name[..60].Trim() : name.Length == 0 ? "Tresor" : name) + kuerzel;
    }

    public string Kennung(string ordner) => Vorsatz + ordner;

    /// <summary>Adresse zu einem Pfad im App-Ordner. Jeder Teil wird einzeln maskiert.</summary>
    internal static string Adresse(string pfad) => Wurzel + ":/" + string.Join('/', pfad.Split('/').Select(Uri.EscapeDataString)) + ":";

    internal async Task<List<(string Name, bool IstOrdner, long Groesse)>> Kinder(string adresse)
    {
        var kinder = new List<(string, bool, long)>();
        string? seite = adresse + "/children?$select=name,folder,size&$top=200";
        while (seite is not null)
        {
            using var antwort = await Senden(HttpMethod.Get, seite);
            if (antwort.StatusCode == HttpStatusCode.NotFound) return [];
            Pruefen(antwort);
            using var inhalt = await Json(antwort) ?? throw new IOException("OneDrive hat unerwartet geantwortet.");
            foreach (var kind in inhalt.RootElement.GetProperty("value").EnumerateArray()) kinder.Add((kind.GetProperty("name").GetString()!, kind.TryGetProperty("folder", out _), kind.TryGetProperty("size", out var groesse) && groesse.TryGetInt64(out var bytes) ? bytes : -1));
            seite = Feld(inhalt, "@odata.nextLink");
            if (seite is not null && !seite.StartsWith("https://graph.microsoft.com/", StringComparison.Ordinal)) throw new IOException("OneDrive hat unerwartet geantwortet.");
        }
        return kinder;
    }

    internal static string Hauptadresse => Wurzel;

    // ---------------------------------------------------------------- Aufrufe

    /// <summary>Ruft Microsoft Graph mit Anmeldung auf. Der Inhalt wird für jeden Versuch neu erzeugt.</summary>
    internal async Task<HttpResponseMessage> Senden(HttpMethod art, string adresse, Func<HttpContent>? inhalt = null)
    {
        var antwort = await MitToken(neu: false);
        if (antwort.StatusCode != HttpStatusCode.Unauthorized) return antwort;
        antwort.Dispose();
        antwort = await MitToken(neu: true);
        if (antwort.StatusCode != HttpStatusCode.Unauthorized) return antwort;
        antwort.Dispose();
        throw Abgelaufen();

        async Task<HttpResponseMessage> MitToken(bool neu)
        {
            var token = await Zugriff(neu);
            return await Roh(() => new(art, adresse) { Content = inhalt?.Invoke(), Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) } });
        }
    }

    /// <summary>Ein Aufruf ohne Anmeldung, auch für die vorab freigegebenen Adressen zum Hoch- und Herunterladen. Wartet bei Überlastung und versucht es erneut.</summary>
    internal async Task<HttpResponseMessage> Roh(Func<HttpRequestMessage> anfrage, CancellationToken abbruch = default)
    {
        for (var versuch = 1; ; versuch++)
        {
            HttpResponseMessage antwort;
            var (art, rechner) = ("", "");
            try
            {
                using var a = anfrage();
                (art, rechner) = (a.Method.Method, a.RequestUri!.Host);
                antwort = await _netz.Value.SendAsync(a, HttpCompletionOption.ResponseHeadersRead, abbruch);
            }
            catch (HttpRequestException e) when (e.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError && versuch < 3)
            {
                // Direkt nach der Rückkehr aus dem Browser hat Android das Netz der App manchmal noch nicht wieder freigegeben.
                await Task.Delay(TimeSpan.FromSeconds(1), _uhr, abbruch);
                continue;
            }
            catch (HttpRequestException e)
            {
                Fehlerprotokoll.Fehler("OneDrive, Verbindung", e);
                throw new IOException("Keine Verbindung zu Microsoft.", e);
            }
            catch (TaskCanceledException e) when (!abbruch.IsCancellationRequested) { throw new IOException("Microsoft antwortet nicht.", e); }
            if (!antwort.IsSuccessStatusCode && antwort.StatusCode is not (HttpStatusCode.NotFound or HttpStatusCode.Found))
                Fehlerprotokoll.Vermerk($"OneDrive antwortet {(int)antwort.StatusCode} auf {art} an {rechner}");
            if (versuch >= Versuche || antwort.StatusCode is not (HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout or HttpStatusCode.BadGateway)) return antwort;
            var warten = antwort.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(1 << versuch);
            antwort.Dispose();
            if (warten > TimeSpan.FromMinutes(1)) throw new IOException("OneDrive ist überlastet. Bitte versuche es später noch einmal.");
            await Task.Delay(warten, _uhr, abbruch);
        }
    }

    internal static void Pruefen(HttpResponseMessage antwort)
    {
        if (antwort.IsSuccessStatusCode) return;
        throw antwort.StatusCode switch
        {
            HttpStatusCode.InsufficientStorage => new FachlicherFehler("Dein OneDrive ist voll. Auf diesem Gerät ist alles gespeichert."),
            HttpStatusCode.Forbidden => new FachlicherFehler("OneDrive verweigert den Zugriff. Bei einem Firmenkonto muss ihn eventuell die Verwaltung freigeben."),
            var code => new IOException($"OneDrive meldet einen Fehler ({(int)code})."),
        };
    }

    internal static async Task<JsonDocument?> Json(HttpResponseMessage antwort)
    {
        try { return JsonDocument.Parse(await antwort.Content.ReadAsByteArrayAsync()); }
        catch (JsonException) { return null; }
        catch (HttpRequestException e) { throw new IOException("Die Verbindung zu Microsoft ist abgebrochen.", e); }
    }

    internal static string? Feld(JsonDocument? inhalt, string name) =>
        inhalt?.RootElement is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var wert) && wert.ValueKind == JsonValueKind.String ? wert.GetString() : null;

    private static string Formular(params (string Name, string Wert)[] felder) => string.Join('&', felder.Select(f => f.Name + "=" + Uri.EscapeDataString(f.Wert)));
    private static string Zufall() => Base64Url(RandomNumberGenerator.GetBytes(32));
    private static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public void Dispose()
    {
        if (_netz.IsValueCreated) _netz.Value.Dispose();
        _anmeldung.Dispose();
    }
}
