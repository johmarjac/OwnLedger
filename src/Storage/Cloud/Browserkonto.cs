using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OwnLedger.Application;

namespace OwnLedger.Storage.Cloud;

/// <summary>Anmeldung im Browser (OAuth 2.0 mit PKCE). Auf dem Gerät bleibt nur das Erneuerungstoken.</summary>
public abstract class Browserkonto(string schluessel, string name, string firma, Func<HttpMessageHandler>? netz, IGeraet geraet, Datenordner ordner, TimeProvider uhr)
    : Cloudkonto(schluessel, name, geraet, ordner), IDisposable
{
    private readonly SemaphoreSlim _anmeldung = new(1, 1);
    private (string Token, DateTimeOffset Bis)? _zugriff;

    internal Netz Netz { get; } = new(name, netz, uhr);

    protected abstract string ClientId { get; }
    protected abstract string Anmeldestelle { get; }
    protected abstract string Tokenstelle { get; }
    /// <summary>Zusätzliche Angaben für die Anmeldeseite.</summary>
    protected abstract (string, string)[] Anmeldeangaben { get; }
    /// <summary>Zusätzliche Angaben beim Holen eines Tokens.</summary>
    protected abstract (string, string)[] Tokenangaben { get; }

    public override bool Verfuegbar => ClientId.Length > 0 && base.Verfuegbar;

    public override async Task Anmelden(IReadOnlyDictionary<string, string>? eingaben, CancellationToken abbruch)
    {
        if (!Verfuegbar) throw new FachlicherFehler($"{Name} ist in dieser Version nicht verfügbar.");
        var pruefwert = Zufall();
        var zustand = Zufall();
        var rueckadresse = "";
        Fehlerprotokoll.Vermerk($"Anmeldung bei {Name} beginnt");
        var antwort = await Geraet.ImBrowserAnmelden(adresse =>
        {
            rueckadresse = adresse;
            return new(Anmeldestelle + "?" + Formular([
                ("client_id", ClientId), ("response_type", "code"), ("redirect_uri", adresse), ("state", zustand),
                ("code_challenge", Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(pruefwert)))), ("code_challenge_method", "S256"), .. Anmeldeangaben]));
        }, abbruch);

        var werte = antwort.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Select(t => t.Split('=', 2))
            .GroupBy(t => t[0]).ToDictionary(g => g.Key, g => Uri.UnescapeDataString((g.First().ElementAtOrDefault(1) ?? "").Replace('+', ' ')));
        if (werte.GetValueOrDefault("state") != zustand) throw new FachlicherFehler("Die Antwort der Anmeldung passt nicht zu dieser App. Bitte versuche es noch einmal.");
        Fehlerprotokoll.Vermerk($"Zurück aus dem Browser: {(werte.ContainsKey("code") ? "angemeldet" : werte.GetValueOrDefault("error"))} {werte.GetValueOrDefault("error_description")?.Split(':')[0]}".TrimEnd());
        if (werte.GetValueOrDefault("error") is { } fehler)
            throw fehler == "access_denied" ? new OperationCanceledException() : new FachlicherFehler($"{firma} hat die Anmeldung abgelehnt ({fehler}).");
        if (werte.GetValueOrDefault("code") is not { Length: > 0 } code) throw new FachlicherFehler("Die Anmeldung wurde nicht abgeschlossen.");

        await _anmeldung.WaitAsync(abbruch);
        try
        {
            await TokenHolen(abbruch, ("grant_type", "authorization_code"), ("code", code), ("redirect_uri", rueckadresse), ("code_verifier", pruefwert));
        }
        catch (IOException e) { throw new FachlicherFehler(firma + " ist gerade nicht erreichbar. Bitte prüfe deine Internetverbindung.", e); }
        finally { _anmeldung.Release(); }
    }

    public override void Abmelden()
    {
        _zugriff = null;
        base.Abmelden();
    }

    /// <param name="abgelehnt">Dieses Token hat der Anbieter gerade nicht angenommen.</param>
    protected virtual async Task<string> Zugriff(string? abgelehnt, CancellationToken abbruch)
    {
        await _anmeldung.WaitAsync(abbruch);
        try
        {
            if (_zugriff is { } z && z.Token != abgelehnt && z.Bis > uhr.GetUtcNow()) return z.Token;
            return await TokenHolen(abbruch, ("grant_type", "refresh_token"), ("refresh_token", Gemerkt()));
        }
        finally { _anmeldung.Release(); }
    }

    private async Task<string> TokenHolen(CancellationToken abbruch, params (string, string)[] felder)
    {
        using var antwort = await Netz.Senden(() => new(HttpMethod.Post, Tokenstelle)
        {
            Content = new StringContent(Formular([("client_id", ClientId), .. Tokenangaben, .. felder]), Encoding.UTF8, "application/x-www-form-urlencoded"),
        }, abbruch);
        using var inhalt = await Json(antwort, abbruch);
        if (!antwort.IsSuccessStatusCode)
        {
            var fehler = Feld(inhalt, "error");
            // Bei Microsoft beginnt die Beschreibung mit der Fehlernummer, dahinter können Kontodaten stehen.
            Fehlerprotokoll.Vermerk($"Anmeldung abgelehnt: {fehler} {Feld(inhalt, "error_description")?.Split(':')[0]}");
            // Die Ablage bleibt: Nur eine neue Anmeldung oder Abmelden ersetzt sie.
            if (fehler is "invalid_grant" or "interaction_required" or "consent_required") throw Abgelaufen();
            throw new FachlicherFehler($"{firma} hat die Anmeldung abgelehnt ({fehler ?? ((int)antwort.StatusCode).ToString()}).");
        }
        var zugriff = Feld(inhalt, "access_token") ?? throw new FachlicherFehler(firma + " hat unerwartet geantwortet.");
        if (Feld(inhalt, "refresh_token") is { } erneuerung) Merken(erneuerung);
        var dauer = inhalt!.RootElement.TryGetProperty("expires_in", out var d) && d.TryGetInt32(out var s) ? s : 300;
        AnmeldungAbgelaufen = false;
        _zugriff = (zugriff, uhr.GetUtcNow().AddSeconds(Math.Max(0, dauer - 120)));
        return zugriff;
    }

    /// <summary>Ruft den Anbieter mit Anmeldung auf. Der Inhalt wird für jeden Versuch neu erzeugt.</summary>
    internal async Task<HttpResponseMessage> Senden(HttpMethod art, string adresse, Func<HttpContent>? inhalt = null, CancellationToken abbruch = default)
    {
        string? token = null;
        for (var versuch = 0; versuch < 2; versuch++)
        {
            var jetzt = token = await Zugriff(token, abbruch);
            var antwort = await Netz.Senden(() => new(art, adresse) { Content = inhalt?.Invoke(), Headers = { Authorization = new AuthenticationHeaderValue("Bearer", jetzt) } }, abbruch);
            if (antwort.StatusCode != HttpStatusCode.Unauthorized) return antwort;
            antwort.Dispose();
        }
        throw Abgelaufen();
    }

    internal async Task<JsonDocument?> Json(HttpResponseMessage antwort, CancellationToken abbruch = default)
    {
        try { return JsonDocument.Parse(await Netz.Inhalt(antwort, abbruch)); }
        catch (JsonException) { return null; }
    }

    internal static string? Feld(JsonDocument? inhalt, string name) =>
        inhalt?.RootElement is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var wert) && wert.ValueKind == JsonValueKind.String ? wert.GetString() : null;

    internal static StringContent JsonText(string json) => new(json, Encoding.UTF8, "application/json");

    private static string Formular((string Name, string Wert)[] felder) => string.Join('&', felder.Select(f => f.Name + "=" + Uri.EscapeDataString(f.Wert)));
    private static string Zufall() => Base64Url(RandomNumberGenerator.GetBytes(32));
    private static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public void Dispose()
    {
        Netz.Dispose();
        _anmeldung.Dispose();
        GC.SuppressFinalize(this);
    }
}
