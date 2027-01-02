using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using OwnLedger.Application;
using OwnLedger.Application.Tresor;

namespace OwnLedger.Storage.Cloud;

/// <summary>Nextcloud über WebDAV. Die Anmeldung läuft im Browser, OwnLedger bekommt ein eigenes App-Passwort (Login Flow v2).</summary>
public sealed class NextcloudKonto(IGeraet geraet, Datenordner ordner, TimeProvider uhr, NextcloudKonto.Zugang? zugang = null) : Cloudkonto("nextcloud", "Nextcloud", geraet, ordner), IDisposable
{
    public sealed record Zugang(Func<HttpMessageHandler>? Netz);

    internal const string Hauptordner = "OwnLedger";
    private static readonly TimeSpan Geduld = TimeSpan.FromMinutes(20);

    internal Netz Netz { get; } = new("Nextcloud", zugang?.Netz, uhr);

    public override string Hinweis => "Gib die Adresse deiner Nextcloud ein. Danach meldest du dich im Browser an und erlaubst den Zugriff. OwnLedger erfährt dein Passwort nicht, sondern bekommt ein eigenes App-Passwort. Die Dateien liegen im Ordner „OwnLedger“. Ein App-Passwort gilt für deine ganze Nextcloud, widerrufen kannst du es dort unter „Sicherheit“.";
    public override IReadOnlyList<Anmeldefeld> Felder { get; } = [new("server", "Adresse der Nextcloud", "https://cloud.example.de")];
    public override IReadOnlyDictionary<string, string> Vorgaben => Angemeldet ? new Dictionary<string, string> { ["server"] = Anmeldung().Server } : base.Vorgaben;

    private sealed record Daten(string Server, string Benutzer, string Name, string Passwort);

    private Daten Anmeldung() => Gemerkt().Split('\n') is [var server, var benutzer, var name, var passwort] ? new(server, benutzer, name, passwort) : throw Abgelaufen();

    public override async Task Anmelden(IReadOnlyDictionary<string, string>? eingaben, CancellationToken abbruch)
    {
        var server = Netz.Serveradresse(eingaben?.GetValueOrDefault("server") ?? "").AbsoluteUri.TrimEnd('/');
        using var beginn = await Versuchen(() => Netz.Senden(() => new(HttpMethod.Post, server + "/index.php/login/v2") { Headers = { { "User-Agent", "OwnLedger" } } }, abbruch));
        using var ablauf = beginn.IsSuccessStatusCode ? JsonDocument.Parse(await Netz.Inhalt(beginn, abbruch)) : throw new FachlicherFehler("Unter dieser Adresse antwortet keine Nextcloud. Bitte prüfe sie.");
        var abfrage = ablauf.RootElement.GetProperty("poll");
        var (marke, stelle) = (abfrage.GetProperty("token").GetString()!, Gleich(abfrage.GetProperty("endpoint").GetString()!));
        await Geraet.BrowserOeffnen(new(Gleich(ablauf.RootElement.GetProperty("login").GetString()!)));

        var ende = uhr.GetUtcNow() + Geduld;
        while (true)
        {
            if (uhr.GetUtcNow() > ende) throw new FachlicherFehler("Die Anmeldung wurde nicht abgeschlossen.");
            await Task.Delay(TimeSpan.FromSeconds(2), uhr, abbruch);
            try
            {
                using var antwort = await Netz.Senden(() => new(HttpMethod.Post, stelle) { Content = new FormUrlEncodedContent([new("token", marke)]) }, abbruch);
                if (!antwort.IsSuccessStatusCode) continue;
                using var ergebnis = JsonDocument.Parse(await Netz.Inhalt(antwort, abbruch));
                var (name, passwort) = (ergebnis.RootElement.GetProperty("loginName").GetString()!, ergebnis.RootElement.GetProperty("appPassword").GetString()!);
                Merken(string.Join('\n', server, await Benutzerkennung(server, name, passwort, abbruch), name, passwort));
                return;
            }
            catch (IOException) { } // Solange der Browser vorne ist, kann Android das Netz der App anhalten.
        }

        // Nextcloud nennt eigene Adressen. Sie dürfen nicht zu einem anderen Rechner führen.
        string Gleich(string adresse) => new Uri(adresse) is var a && a.Host == new Uri(server).Host && Netz.Serveradresse(a.GetLeftPart(UriPartial.Path)) is not null ? adresse
            : throw new FachlicherFehler("Die Nextcloud verweist für die Anmeldung auf eine andere Adresse: " + a.Host + ". Bitte gib diese ein.");

        async Task<HttpResponseMessage> Versuchen(Func<Task<HttpResponseMessage>> aufruf)
        {
            try { return await aufruf(); }
            catch (IOException e) { throw new FachlicherFehler("Die Nextcloud ist nicht erreichbar. Bitte prüfe die Adresse und deine Internetverbindung.", e); }
        }
    }

    /// <summary>Anmelden kann man sich auch mit der E-Mail-Adresse. In den Pfaden steht aber die Kennung.</summary>
    private async Task<string> Benutzerkennung(string server, string name, string passwort, CancellationToken abbruch)
    {
        using var antwort = await Netz.Senden(() => new HttpRequestMessage(HttpMethod.Get, server + "/ocs/v2.php/cloud/user?format=json") { Headers = { Authorization = Ausweis(name, passwort) } }.Mit("OCS-APIRequest", "true"), abbruch);
        if (!antwort.IsSuccessStatusCode) throw new FachlicherFehler($"Die Nextcloud hat die Anmeldung nicht angenommen ({(int)antwort.StatusCode}).");
        using var inhalt = JsonDocument.Parse(await Netz.Inhalt(antwort, abbruch));
        return inhalt.RootElement.GetProperty("ocs").GetProperty("data").GetProperty("id").GetString()!;
    }

    private static AuthenticationHeaderValue Ausweis(string name, string passwort) => new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(name + ":" + passwort)));

    /// <param name="pfad">Unterhalb des Hauptordners.</param>
    internal async Task<HttpResponseMessage> Senden(string art, string pfad, Action<HttpRequestMessage>? ergaenzen = null, CancellationToken abbruch = default)
    {
        var daten = Anmeldung();
        var antwort = await Netz.Senden(() =>
        {
            var anfrage = new HttpRequestMessage(new(art), Adresse(pfad)) { Headers = { Authorization = Ausweis(daten.Name, daten.Passwort) } };
            ergaenzen?.Invoke(anfrage);
            return anfrage;
        }, abbruch);
        if (antwort.StatusCode != HttpStatusCode.Unauthorized) return antwort;
        antwort.Dispose();
        throw Abgelaufen();
    }

    internal string Adresse(string pfad)
    {
        var daten = Anmeldung();
        return $"{daten.Server}/remote.php/dav/files/{Uri.EscapeDataString(daten.Benutzer)}/{Hauptordner}{(pfad.Length == 0 ? "" : "/" + Maskiert(pfad))}";
    }

    internal async Task<List<(string Name, bool IstOrdner, long Groesse)>> Kinder(string pfad, CancellationToken abbruch = default)
    {
        using var antwort = await Senden("PROPFIND", pfad, a =>
        {
            a.Headers.Add("Depth", "1");
            a.Content = new StringContent("""<?xml version="1.0"?><d:propfind xmlns:d="DAV:"><d:prop><d:resourcetype/><d:getcontentlength/></d:prop></d:propfind>""", Encoding.UTF8, "application/xml");
        }, abbruch);
        if (antwort.StatusCode == HttpStatusCode.NotFound) return [];
        Pruefen(antwort);
        XDocument liste;
        try { liste = XDocument.Load(new MemoryStream(await Netz.Inhalt(antwort, abbruch))); }
        catch (System.Xml.XmlException e) { throw new IOException("Nextcloud hat unerwartet geantwortet.", e); }
        XNamespace d = "DAV:";
        // Der erste Eintrag ist der Ordner selbst.
        return [.. liste.Root!.Elements(d + "response").Skip(1).Select(r => (
            Uri.UnescapeDataString(r.Element(d + "href")!.Value.TrimEnd('/').Split('/')[^1]),
            r.Descendants(d + "collection").Any(),
            long.TryParse(r.Descendants(d + "getcontentlength").FirstOrDefault()?.Value, CultureInfo.InvariantCulture, out var groesse) ? groesse : -1))];
    }

    protected override async Task<IEnumerable<string>> Tresorordner() => (await Kinder("")).Where(k => k.IstOrdner).Select(k => k.Name);

    internal override ISpeicherort Ort(string tresorordner) => new NextcloudOrdner(this, tresorordner);

    internal static void Pruefen(HttpResponseMessage antwort)
    {
        if (antwort.IsSuccessStatusCode) return;
        throw antwort.StatusCode switch
        {
            HttpStatusCode.InsufficientStorage => new FachlicherFehler("In deiner Nextcloud ist kein Platz mehr. Auf diesem Gerät ist alles gespeichert."),
            HttpStatusCode.Forbidden => new FachlicherFehler("Die Nextcloud verweigert den Zugriff auf den Ordner „OwnLedger“."),
            HttpStatusCode.RequestEntityTooLarge => new FachlicherFehler("Der Server der Nextcloud nimmt so große Dateien nicht an. Die Grenze stellt dort die Verwaltung ein."),
            var code => new IOException($"Nextcloud meldet einen Fehler ({(int)code})."),
        };
    }

    public void Dispose() => Netz.Dispose();
}

internal static class Anfragen
{
    public static HttpRequestMessage Mit(this HttpRequestMessage anfrage, string name, string wert)
    {
        anfrage.Headers.TryAddWithoutValidation(name, wert);
        return anfrage;
    }
}

internal sealed class NextcloudOrdner(NextcloudKonto konto, string ordner) : ISpeicherort
{
    public string Name => "Nextcloud, " + ordner;
    public int Gleichzeitig => 4;

    public async Task<bool> Erreichbar(CancellationToken abbruch = default)
    {
        try
        {
            using var antwort = await konto.Senden("PROPFIND", "", a => a.Headers.Add("Depth", "0"), abbruch);
            if (antwort.StatusCode != HttpStatusCode.NotFound) NextcloudKonto.Pruefen(antwort);
            return true;
        }
        catch (IOException) { return false; }
    }

    public async Task<IReadOnlyDictionary<string, long>> Groessen(string unterordner, CancellationToken abbruch = default) =>
        (await konto.Kinder(Pfad(unterordner), abbruch)).Where(k => !k.IstOrdner).ToDictionary(k => k.Name, k => k.Groesse);

    public async Task<Stream?> Lesen(string pfad, CancellationToken abbruch = default)
    {
        var antwort = await konto.Senden("GET", Pfad(pfad), null, abbruch);
        try
        {
            if (antwort.StatusCode == HttpStatusCode.NotFound)
            {
                antwort.Dispose();
                return null;
            }
            NextcloudKonto.Pruefen(antwort);
            return await konto.Netz.Strom(antwort);
        }
        catch
        {
            antwort.Dispose();
            throw;
        }
    }

    public async Task Schreiben(string pfad, Stream inhalt, CancellationToken abbruch = default)
    {
        for (var versuch = 0; ; versuch++)
        {
            using var antwort = await konto.Senden("PUT", Pfad(pfad), a => a.Content = Netz.Hochladen(inhalt, 0, inhalt.Length), abbruch);
            if (versuch > 0 || antwort.StatusCode is not (HttpStatusCode.NotFound or HttpStatusCode.Conflict))
            {
                NextcloudKonto.Pruefen(antwort);
                return;
            }
            // Der Ordner fehlt noch. Ist ein anderes Gerät schneller, meldet der Server 405.
            foreach (var fehlend in new[] { "", ordner, pfad.Contains('/') ? Pfad(pfad[..pfad.IndexOf('/')]) : null }.OfType<string>())
                using (var neu = await konto.Senden("MKCOL", fehlend, null, abbruch))
                    if (neu.StatusCode != HttpStatusCode.MethodNotAllowed) NextcloudKonto.Pruefen(neu);
        }
    }

    public async Task Umbenennen(string pfad, string neuerName)
    {
        var ziel = Pfad(pfad.Contains('/') ? pfad[..(pfad.IndexOf('/') + 1)] + neuerName : neuerName);
        using var antwort = await konto.Senden("MOVE", Pfad(pfad), a => a.Mit("Destination", konto.Adresse(ziel)).Mit("Overwrite", "T"));
        NextcloudKonto.Pruefen(antwort);
    }

    public async Task Loeschen(string pfad)
    {
        using var antwort = await konto.Senden("DELETE", Pfad(pfad));
        if (antwort.StatusCode != HttpStatusCode.NotFound) NextcloudKonto.Pruefen(antwort);
    }

    private string Pfad(string pfad) => pfad.Length == 0 ? ordner : ordner + "/" + pfad;
}
