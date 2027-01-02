using System.Net;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace OwnLedger.Storage.Tests;

/// <summary>Gemeinsames der nachgebauten Anbieter.</summary>
internal abstract class FalscherServer : HttpMessageHandler
{
    private readonly SemaphoreSlim _einzeln = new(1, 1);
    public bool Offline { get; set; }
    /// <summary>Beantwortet die nächsten Aufrufe damit, ohne sie auszuführen.</summary>
    public Func<HttpRequestMessage, HttpResponseMessage?>? Stattdessen { get; set; }
    public List<string> Aufrufe { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage anfrage, CancellationToken abbruch)
    {
        if (Offline) throw new HttpRequestException("offline");
        var inhalt = anfrage.Content is null ? [] : await anfrage.Content.ReadAsByteArrayAsync(abbruch);
        abbruch.ThrowIfCancellationRequested();
        await _einzeln.WaitAsync(abbruch);
        try
        {
            Aufrufe.Add(anfrage.Method + " " + anfrage.RequestUri!.PathAndQuery);
            return Stattdessen?.Invoke(anfrage) ?? Antworten(anfrage, anfrage.RequestUri, inhalt);
        }
        finally { _einzeln.Release(); }
    }

    protected abstract HttpResponseMessage Antworten(HttpRequestMessage anfrage, Uri adresse, byte[] inhalt);

    protected static Dictionary<string, string> Werte(string formular) => formular.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Select(t => t.Split('=', 2)).ToDictionary(t => t[0], t => Uri.UnescapeDataString(t[1]));
    public static HttpResponseMessage Text(string text, HttpStatusCode code = HttpStatusCode.OK, string art = "application/json") => new(code) { Content = new StringContent(text, Encoding.UTF8, art) };
}

internal sealed class FalscheNextcloud : FalscherServer
{
    private const string Dav = "/wolke/remote.php/dav/files/", Benutzer = "u 1";
    public Dictionary<string, byte[]> Dateien { get; } = [];
    public HashSet<string> Ordner { get; } = [""];
    public string Passwort { get; set; } = "geheim-1";
    public string Anmeldeseite { get; set; } = "https://wolke.example/wolke/login/v2/flow/abc";
    public bool Erlaubt { get; set; }

    protected override HttpResponseMessage Antworten(HttpRequestMessage anfrage, Uri adresse, byte[] inhalt)
    {
        Assert.Equal("wolke.example", adresse.Host);
        switch (anfrage.Method.Method, adresse.AbsolutePath)
        {
            case ("POST", "/wolke/index.php/login/v2"): return Text($$"""{"poll":{"token":"marke","endpoint":"https://wolke.example/wolke/login/v2/poll"},"login":"{{Anmeldeseite}}"}""");
            case ("POST", "/wolke/login/v2/poll"):
                Assert.Equal("marke", Werte(Encoding.UTF8.GetString(inhalt))["token"]);
                return Erlaubt ? Text($$"""{"server":"https://wolke.example/wolke","loginName":"ich@example.de","appPassword":"{{Passwort}}"}""") : Text("[]", HttpStatusCode.NotFound);
        }
        if (anfrage.Headers.Authorization?.Parameter != Convert.ToBase64String(Encoding.UTF8.GetBytes("ich@example.de:" + Passwort))) return new(HttpStatusCode.Unauthorized);
        if (adresse.AbsolutePath == "/wolke/ocs/v2.php/cloud/user")
        {
            Assert.Equal("true", anfrage.Headers.GetValues("OCS-APIRequest").Single());
            return Text("{\"ocs\":{\"data\":{\"id\":\"" + Benutzer + "\"}}}");
        }
        var pfad = Pfad(adresse.AbsolutePath);
        var eltern = pfad.Contains('/') ? pfad[..pfad.LastIndexOf('/')] : "";
        switch (anfrage.Method.Method)
        {
            case "PROPFIND":
                if (!Ordner.Contains(pfad)) return new(HttpStatusCode.NotFound);
                var kinder = anfrage.Headers.GetValues("Depth").Single() == "0" ? [] : Ordner.Concat(Dateien.Keys).Where(k => k.Length > 0 && (k.Contains('/') ? k[..k.LastIndexOf('/')] : "") == pfad);
                XNamespace d = "DAV:";
                XElement Eintrag(string p) => new(d + "response", new XElement(d + "href", Dav + Uri.EscapeDataString(Benutzer) + "/" + string.Join('/', p.Split('/').Select(Uri.EscapeDataString)) + (Ordner.Contains(p) ? "/" : "")),
                    new XElement(d + "propstat", new XElement(d + "prop", new XElement(d + "resourcetype", Ordner.Contains(p) ? new XElement(d + "collection") : null), Dateien.TryGetValue(p, out var b) ? new XElement(d + "getcontentlength", b.Length) : null)));
                return Text(new XElement(d + "multistatus", new[] { pfad }.Concat(kinder).Select(Eintrag)).ToString(), HttpStatusCode.MultiStatus, "application/xml");
            case "GET": return Dateien.TryGetValue(pfad, out var daten) ? new(HttpStatusCode.OK) { Content = new ByteArrayContent(daten) } : new(HttpStatusCode.NotFound);
            case "PUT":
                if (!Ordner.Contains(eltern)) return new(HttpStatusCode.Conflict);
                Dateien[pfad] = inhalt;
                return new(HttpStatusCode.Created);
            case "MKCOL": return new(!Ordner.Contains(eltern) ? HttpStatusCode.Conflict : Ordner.Add(pfad) ? HttpStatusCode.Created : HttpStatusCode.MethodNotAllowed);
            case "MOVE":
                Assert.Equal("T", anfrage.Headers.GetValues("Overwrite").Single());
                if (!Dateien.Remove(pfad, out var inhalt2)) return new(HttpStatusCode.NotFound);
                Dateien[Pfad(new Uri(anfrage.Headers.GetValues("Destination").Single()).AbsolutePath)] = inhalt2;
                return new(HttpStatusCode.NoContent);
            case "DELETE": return new(Dateien.Remove(pfad) ? HttpStatusCode.NoContent : HttpStatusCode.NotFound);
            default: throw new InvalidOperationException(anfrage.Method.Method);
        }
    }

    private static string Pfad(string adresse)
    {
        var vorsatz = Dav + Uri.EscapeDataString(Benutzer);
        Assert.StartsWith(vorsatz, adresse);
        return Uri.UnescapeDataString(adresse[vorsatz.Length..].Trim('/'));
    }
}

internal sealed class FalscherS3 : FalscherServer
{
    public SortedDictionary<string, byte[]> Dateien { get; } = new(StringComparer.Ordinal);
    public int Seitengroesse { get; set; } = 1000;
    public string Region { get; set; } = "eu-central-1";

    public static HttpResponseMessage Fehler(string code, HttpStatusCode status) => Text($"<Error><Code>{code}</Code></Error>", status, "application/xml");

    protected override HttpResponseMessage Antworten(HttpRequestMessage anfrage, Uri adresse, byte[] inhalt)
    {
        var ausweis = anfrage.Headers.GetValues("Authorization").Single();
        Assert.Matches(@"^AWS4-HMAC-SHA256 Credential=\w+/\d{8}/[\w-]+/s3/aws4_request, SignedHeaders=host;x-amz-content-sha256(;x-amz-copy-source)?;x-amz-date, Signature=[0-9a-f]{64}$", ausweis);
        if (!ausweis.Contains("Credential=SCHLUESSEL/", StringComparison.Ordinal)) return Fehler("InvalidAccessKeyId", HttpStatusCode.Forbidden);
        if (!ausweis.Contains("/" + Region + "/", StringComparison.Ordinal)) return Fehler("AuthorizationHeaderMalformed", HttpStatusCode.BadRequest);
        var teile = Uri.UnescapeDataString(adresse.AbsolutePath).TrimStart('/').Split('/', 2);
        if (teile[0] != "eimer") return Fehler("NoSuchBucket", HttpStatusCode.NotFound);
        var schluessel = teile.ElementAtOrDefault(1) ?? "";
        switch (anfrage.Method.Method)
        {
            case "GET" when schluessel.Length == 0: return Liste(Werte(adresse.Query));
            case "GET": return Dateien.TryGetValue(schluessel, out var daten) ? new(HttpStatusCode.OK) { Content = new ByteArrayContent(daten) } : Fehler("NoSuchKey", HttpStatusCode.NotFound);
            case "PUT" when anfrage.Headers.TryGetValues("x-amz-copy-source", out var quelle):
                var von = Uri.UnescapeDataString(quelle.Single());
                Assert.StartsWith("/eimer/", von);
                if (!Dateien.TryGetValue(von["/eimer/".Length..], out var original)) return Fehler("NoSuchKey", HttpStatusCode.NotFound);
                Dateien[schluessel] = original;
                return Text("<CopyObjectResult><ETag>1</ETag></CopyObjectResult>", art: "application/xml");
            case "PUT": Dateien[schluessel] = inhalt; return new(HttpStatusCode.OK);
            case "DELETE": Dateien.Remove(schluessel); return new(HttpStatusCode.NoContent);
            default: throw new InvalidOperationException(anfrage.Method.Method);
        }
    }

    private HttpResponseMessage Liste(Dictionary<string, string> werte)
    {
        Assert.Equal("2", werte["list-type"]);
        var vorsatz = werte["prefix"];
        var treffer = Dateien.Where(d => d.Key.StartsWith(vorsatz, StringComparison.Ordinal)).Select(d => (Teil: d.Key[vorsatz.Length..], d.Value.Length))
            .Select(d => d.Teil.Contains('/') ? (Name: d.Teil[..(d.Teil.IndexOf('/') + 1)], Laenge: -1) : (Name: d.Teil, Laenge: d.Length)).Distinct().ToList();
        var ab = werte.TryGetValue("continuation-token", out var marke) ? int.Parse(marke.TrimEnd('=', '+')) : 0;
        XNamespace n = "http://s3.amazonaws.com/doc/2006-03-01/";
        return Text(new XElement(n + "ListBucketResult", new XElement(n + "IsTruncated", ab + Seitengroesse < treffer.Count ? "true" : "false"),
            ab + Seitengroesse < treffer.Count ? new XElement(n + "NextContinuationToken", ab + Seitengroesse + "+=") : null,
            treffer.Skip(ab).Take(Seitengroesse).Select(t => t.Laenge < 0 ? new XElement(n + "CommonPrefixes", new XElement(n + "Prefix", vorsatz + t.Name)) : new XElement(n + "Contents", new XElement(n + "Key", vorsatz + t.Name), new XElement(n + "Size", t.Laenge)))).ToString(), art: "application/xml");
    }
}

internal sealed class FalschesGoogleDrive : FalscherServer
{
    public sealed class Datei
    {
        public required string Id, Name, Eltern;
        public bool IstOrdner;
        public int Angelegt;
        public byte[] Inhalt = [];
    }

    private readonly Dictionary<string, (Datei Ziel, bool Neu, MemoryStream Inhalt)> _sitzungen = [];
    private int _nummer;
    public List<Datei> Dateien { get; } = [];
    public string Zugriff { get; set; } = "z1";
    public int Seitengroesse { get; set; } = 1000;

    public Uri Anmelden(Uri adresse)
    {
        var werte = Werte(adresse.Query);
        Assert.Equal(("https://www.googleapis.com/auth/drive.file", "offline", "S256"), (werte["scope"], werte["access_type"], werte["code_challenge_method"]));
        return new($"{werte["redirect_uri"]}/?code=einmal&state={werte["state"]}");
    }

    public Datei Anlegen(string name, string eltern, bool ordner = false, byte[]? inhalt = null)
    {
        var d = new Datei { Id = "id" + ++_nummer, Name = name, Eltern = eltern, IstOrdner = ordner, Angelegt = _nummer, Inhalt = inhalt ?? [] };
        Dateien.Add(d);
        return d;
    }

    protected override HttpResponseMessage Antworten(HttpRequestMessage anfrage, Uri adresse, byte[] inhalt)
    {
        if (adresse.Host == "oauth2.googleapis.com")
        {
            var werte = Werte(Encoding.UTF8.GetString(inhalt));
            Assert.Equal("app-geheim", werte["client_secret"]);
            // Beim Erneuern schickt Google kein neues Erneuerungstoken mit.
            return Text($$"""{"access_token":"{{Zugriff}}",{{(werte["grant_type"] == "authorization_code" ? "\"refresh_token\":\"e1\"," : "")}}"expires_in":3600}""");
        }
        Assert.Equal("www.googleapis.com", adresse.Host);
        var hochladen = adresse.AbsolutePath.StartsWith("/upload", StringComparison.Ordinal);
        var suche = Werte(adresse.Query);
        if (hochladen && suche.TryGetValue("sitzung", out var sitzung)) return Stueck(anfrage, sitzung, inhalt);
        if (anfrage.Headers.Authorization?.Parameter != Zugriff) return new(HttpStatusCode.Unauthorized);
        var id = adresse.AbsolutePath.Split("/drive/v3/files")[1].Trim('/');
        var datei = Dateien.Find(d => d.Id == id);
        if (id.Length > 0 && datei is null) return new(HttpStatusCode.NotFound);
        using var angaben = inhalt.Length > 0 ? JsonDocument.Parse(inhalt) : null;
        string Angabe(string name) => angaben!.RootElement.GetProperty(name).GetString()!;
        switch (anfrage.Method.Method)
        {
            case "GET" when id.Length == 0 && !suche.ContainsKey("q"): return Text("""{"files":[]}""");
            case "GET" when id.Length == 0: return Liste(suche);
            case "GET": return new(HttpStatusCode.OK) { Content = new ByteArrayContent(datei!.Inhalt) };
            case "DELETE": Dateien.Remove(datei!); return new(HttpStatusCode.NoContent);
            case "POST" or "PATCH" when hochladen:
                var ziel = datei ?? new Datei { Id = "id" + ++_nummer, Name = Angabe("name"), Eltern = angaben!.RootElement.GetProperty("parents")[0].GetString()! };
                _sitzungen["s" + ++_nummer] = (ziel, datei is null, new());
                return new(HttpStatusCode.OK) { Headers = { Location = new($"https://www.googleapis.com/upload/drive/v3/files?sitzung=s{_nummer}") } };
            case "POST": return Text($$"""{"id":"{{Anlegen(Angabe("name"), angaben!.RootElement.GetProperty("parents")[0].GetString()!, ordner: true).Id}}"}""");
            case "PATCH": datei!.Name = Angabe("name"); return Text("{}");
            default: throw new InvalidOperationException(anfrage.Method.Method);
        }
    }

    private HttpResponseMessage Stueck(HttpRequestMessage anfrage, string sitzung, byte[] inhalt)
    {
        var (ziel, neu, bisher) = _sitzungen[sitzung];
        var bereich = anfrage.Content!.Headers.ContentRange;
        if (bereich is not null) Assert.Equal((bisher.Length, bisher.Length + inhalt.Length - 1), (bereich.From, bereich.To));
        bisher.Write(inhalt);
        if (bereich is not null && bisher.Length < bereich.Length)
        {
            Assert.Equal(0, inhalt.Length % (256 * 1024));
            var weiter = new HttpResponseMessage(HttpStatusCode.PermanentRedirect);
            weiter.Headers.TryAddWithoutValidation("Range", $"bytes=0-{bisher.Length - 1}");
            return weiter;
        }
        ziel.Inhalt = bisher.ToArray();
        if (neu) { ziel.Angelegt = ++_nummer; Dateien.Add(ziel); }
        return Text("{}");
    }

    private HttpResponseMessage Liste(Dictionary<string, string> suche)
    {
        var m = System.Text.RegularExpressions.Regex.Match(suche["q"], @"^'(\w+)' in parents and trashed = false(?: and name = '(.*)')?$");
        Assert.True(m.Success, suche["q"]);
        Assert.Equal("createdTime", suche["orderBy"]);
        var name = m.Groups[2].Success ? m.Groups[2].Value.Replace("\\'", "'").Replace("\\\\", "\\") : null;
        var alle = Dateien.Where(d => d.Eltern == m.Groups[1].Value && (name is null || d.Name == name)).OrderBy(d => d.Angelegt).ToList();
        var ab = suche.TryGetValue("pageToken", out var t) ? int.Parse(t) : 0;
        return Text(JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["files"] = alle.Skip(ab).Take(Seitengroesse).Select(d => new Dictionary<string, string>
            {
                ["id"] = d.Id, ["name"] = d.Name, ["createdTime"] = $"2027-01-01T00:00:{d.Angelegt / 1000:00}.{d.Angelegt % 1000:000}Z",
                ["mimeType"] = d.IstOrdner ? "application/vnd.google-apps.folder" : "application/octet-stream", ["size"] = d.Inhalt.Length.ToString(),
            }),
            ["nextPageToken"] = ab + Seitengroesse < alle.Count ? (ab + Seitengroesse).ToString() : null,
        }));
    }
}
