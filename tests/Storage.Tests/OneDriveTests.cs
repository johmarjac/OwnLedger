using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OwnLedger.Application;
using OwnLedger.Application.Tresor;
using OwnLedger.Storage.OneDrive;

namespace OwnLedger.Storage.Tests;

/// <summary>Verhält sich wie Anmeldestelle und Graph, soweit OwnLedger sie nutzt, und ist bei Fehlern der App streng.</summary>
internal sealed class FalschesOneDrive : HttpMessageHandler
{
    private const string Wurzel = "/v1.0/me/drive/special/approot";
    private readonly Dictionary<string, (string Ziel, MemoryStream Inhalt)> _sitzungen = [];
    private string? _pruefsumme;
    private int _nummer;

    public Dictionary<string, byte[]> Dateien { get; } = [];
    public HashSet<string> Ordner { get; } = [];
    public string Erneuerung { get; set; } = "";
    public string Zugriff { get; set; } = "";
    public bool Offline { get; set; }
    public bool ErsetztNicht { get; set; }
    public int Ueberlastet { get; set; }
    public int Seitengroesse { get; set; } = 200;
    public List<string> Aufrufe { get; } = [];

    /// <summary>Ersetzt Browser und Benutzer: prüft die Anmeldeadresse und liefert die Rückkehr zur App.</summary>
    public Uri Anmelden(Uri adresse)
    {
        var werte = Werte(adresse.Query.TrimStart('?'));
        Assert.Equal(("code", "S256", "app-1"), (werte["response_type"], werte["code_challenge_method"], werte["client_id"]));
        Assert.Equal("Files.ReadWrite.AppFolder offline_access", werte["scope"]);
        _pruefsumme = werte["code_challenge"];
        return new($"{werte["redirect_uri"]}/?code=einmal&state={werte["state"]}");
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage anfrage, CancellationToken abbruch)
    {
        if (Offline) throw new HttpRequestException("offline");
        if (Ueberlastet > 0) { Ueberlastet--; return new(HttpStatusCode.TooManyRequests) { Headers = { RetryAfter = new(TimeSpan.Zero) } }; }
        var adresse = anfrage.RequestUri!;
        Aufrufe.Add(anfrage.Method + " " + adresse.AbsolutePath);
        var inhalt = anfrage.Content is null ? [] : await anfrage.Content.ReadAsByteArrayAsync(abbruch);
        return adresse.Host switch
        {
            "login.microsoftonline.com" => Token(Werte(Encoding.UTF8.GetString(inhalt))),
            "graph.microsoft.com" => anfrage.Headers.Authorization is { Scheme: "Bearer", Parameter: { } t } && t == Zugriff ? Graph(anfrage, adresse, inhalt) : new(HttpStatusCode.Unauthorized),
            "ablage.example" => Ablage(anfrage, adresse, inhalt),
            _ => throw new InvalidOperationException("Fremder Server: " + adresse.Host),
        };
    }

    private HttpResponseMessage Token(Dictionary<string, string> werte)
    {
        var gueltig = werte["grant_type"] == "authorization_code"
            ? werte["code"] == "einmal" && Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(werte["code_verifier"]))).TrimEnd('=').Replace('+', '-').Replace('/', '_') == _pruefsumme
            : werte["refresh_token"] == Erneuerung;
        if (!gueltig) return Json("""{"error":"invalid_grant"}""", HttpStatusCode.BadRequest);
        (Zugriff, Erneuerung) = ("z" + ++_nummer, "e" + _nummer);
        return Json($$"""{"access_token":"{{Zugriff}}","refresh_token":"{{Erneuerung}}","expires_in":3600}""");
    }

    private HttpResponseMessage Graph(HttpRequestMessage anfrage, Uri adresse, byte[] inhalt)
    {
        var rest = Uri.UnescapeDataString(adresse.AbsolutePath)[Wurzel.Length..];
        if (rest.Length == 0) return Json("""{"id":"1","folder":{}}""");
        var (pfad, aktion) = rest.StartsWith(":/", StringComparison.Ordinal) ? (rest[2..rest.LastIndexOf(':')], rest[(rest.LastIndexOf(':') + 1)..]) : ("", rest);
        var eltern = pfad.Contains('/') ? pfad[..pfad.LastIndexOf('/')] : "";
        switch (anfrage.Method.Method, aktion)
        {
            case ("GET", "/children"):
                if (pfad.Length > 0 && !Ordner.Contains(pfad)) return new(HttpStatusCode.NotFound);
                var vorsatz = pfad.Length == 0 ? "" : pfad + "/";
                var alle = Ordner.Where(o => o.StartsWith(vorsatz, StringComparison.Ordinal) && !o[vorsatz.Length..].Contains('/')).Select(o => "{\"name\":" + JsonSerializer.Serialize(o[vorsatz.Length..]) + ",\"folder\":{}}")
                    .Concat(Dateien.Keys.Where(d => d.StartsWith(vorsatz, StringComparison.Ordinal) && !d[vorsatz.Length..].Contains('/')).Select(d => "{\"name\":" + JsonSerializer.Serialize(d[vorsatz.Length..]) + ",\"size\":" + Dateien[d].Length + "}")).ToList();
                var ab = adresse.Query.Contains("ab=", StringComparison.Ordinal) ? int.Parse(adresse.Query[(adresse.Query.IndexOf("ab=", StringComparison.Ordinal) + 3)..]) : 0;
                var weiter = ab + Seitengroesse < alle.Count ? $",\"@odata.nextLink\":\"https://graph.microsoft.com{adresse.AbsolutePath}?ab={ab + Seitengroesse}\"" : "";
                return Json("{\"value\":[" + string.Join(',', alle.Skip(ab).Take(Seitengroesse)) + "]" + weiter + "}");
            case ("POST", "/children"):
                using (var neu = JsonDocument.Parse(inhalt)) return Ordner.Add((pfad.Length == 0 ? "" : pfad + "/") + neu.RootElement.GetProperty("name").GetString()) ? new(HttpStatusCode.Created) : new(HttpStatusCode.Conflict);
            case ("GET", "/content"):
                return Dateien.ContainsKey(pfad) ? new(HttpStatusCode.Found) { Headers = { Location = new("https://ablage.example/lesen?" + Uri.EscapeDataString(pfad)) } } : new(HttpStatusCode.NotFound);
            case ("PUT", "/content"):
                if (!Ordner.Contains(eltern)) return new(HttpStatusCode.NotFound);
                Dateien[pfad] = inhalt;
                return new(HttpStatusCode.Created);
            case ("POST", "/createUploadSession"):
                if (!Ordner.Contains(eltern)) return new(HttpStatusCode.NotFound);
                _sitzungen["s" + ++_nummer] = (pfad, new());
                return Json($$"""{"uploadUrl":"https://ablage.example/s{{_nummer}}"}""");
            case ("PATCH", ""):
                if (!Dateien.TryGetValue(pfad, out var daten)) return new(HttpStatusCode.NotFound);
                using (var auftrag = JsonDocument.Parse(inhalt))
                {
                    var ziel = eltern + "/" + auftrag.RootElement.GetProperty("name").GetString();
                    if (Dateien.ContainsKey(ziel) && ErsetztNicht) return new(HttpStatusCode.Conflict);
                    Dateien.Remove(pfad);
                    Dateien[ziel] = daten;
                    return Json("{}");
                }
            case ("DELETE", ""): return new(Dateien.Remove(pfad) ? HttpStatusCode.NoContent : HttpStatusCode.NotFound);
            default: throw new InvalidOperationException(anfrage.Method + " " + aktion);
        }
    }

    private HttpResponseMessage Ablage(HttpRequestMessage anfrage, Uri adresse, byte[] inhalt)
    {
        Assert.Null(anfrage.Headers.Authorization);
        if (anfrage.Method == HttpMethod.Get) return new(HttpStatusCode.OK) { Content = new ByteArrayContent(Dateien[Uri.UnescapeDataString(adresse.Query[1..])]) };
        var (ziel, bisher) = _sitzungen[adresse.AbsolutePath[1..]];
        var bereich = anfrage.Content!.Headers.ContentRange!;
        Assert.Equal((bisher.Length, bisher.Length + inhalt.Length - 1), (bereich.From, bereich.To));
        bisher.Write(inhalt);
        if (bisher.Length < bereich.Length) { Assert.Equal(0, inhalt.Length % (320 * 1024)); return new(HttpStatusCode.Accepted); }
        Dateien[ziel] = bisher.ToArray();
        return new(HttpStatusCode.Created);
    }

    private static Dictionary<string, string> Werte(string formular) => formular.Split('&').Select(t => t.Split('=')).ToDictionary(t => t[0], t => Uri.UnescapeDataString(t[1]));
    private static HttpResponseMessage Json(string json, HttpStatusCode code = HttpStatusCode.OK) => new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}

public sealed class OneDriveTests : IDisposable
{
    private static CancellationToken Ende => TestContext.Current.CancellationToken;
    private readonly FalschesOneDrive _server = new();
    private readonly string _ordner = Directory.CreateTempSubdirectory("ownledger").FullName;
    private readonly List<IDisposable> _offen = [];

    private sealed class Browsergeraet(FalschesOneDrive server) : IGeraet
    {
        private readonly EinfachesGeraet _sonst = new();
        public Func<Uri, Uri>? Antwort { get; set; }
        public string Name => "Test";
        public Task<string?> BiometrieHindernis() => _sonst.BiometrieHindernis();
        public bool HatSchluessel(Guid tresor) => false;
        public Task SchluesselHinterlegen(Guid tresor, byte[] schluessel) => Task.CompletedTask;
        public Task<byte[]?> SchluesselHolen(Guid tresor) => _sonst.SchluesselHolen(tresor);
        public void SchluesselVergessen(Guid tresor) { }
        public bool HatKamera => false;
        public Task<byte[]?> FotoAufnehmen() => _sonst.FotoAufnehmen();
        public Task<IReadOnlyList<byte[]>?> PdfAnzeigen(byte[] pdf, int hoechstensSeiten) => _sonst.PdfAnzeigen(pdf, hoechstensSeiten);
        public bool ErkenntText => false;
        public Task<string?> TextErkennen(byte[] bild) => _sonst.TextErkennen(bild);
        public bool KannAnmelden => true;
        public Task<Uri> ImBrowserAnmelden(Func<string, Uri> adresse, CancellationToken abbruch) => Task.FromResult((Antwort ?? server.Anmelden)(adresse("de.ownledger.app://anmeldung")));
        public byte[] Schuetzen(byte[] klartext) => [.. klartext.Select(b => (byte)(b ^ 0x5A))];
        public byte[] Entschuetzen(byte[] geschuetzt) => Schuetzen(geschuetzt);
    }

    private sealed class KeinOrdner : IOrdnerAnbieter
    {
        public Task<ISpeicherort?> Oeffnen(string kennung) => Task.FromResult<ISpeicherort?>(null);
    }

    private (OneDriveKonto Konto, Browsergeraet Geraet) Konto(string name = "a", string clientId = "app-1")
    {
        var geraet = new Browsergeraet(_server);
        var ordner = Directory.CreateDirectory(Path.Combine(_ordner, name)).FullName;
        var konto = new OneDriveKonto(new(clientId, () => _server), geraet, new(ordner), TimeProvider.System);
        return (konto, geraet);
    }

    private Testgeraet Geraet(string name, OneDriveKonto konto)
    {
        var g = new Testgeraet(name, anbieter: new Speicherorte(new KeinOrdner(), konto));
        _offen.Add(g);
        return g;
    }

    public void Dispose()
    {
        _offen.ForEach(g => g.Dispose());
        Directory.Delete(_ordner, true);
    }

    [Fact]
    public async Task ZweiGeraeteArbeitenUeberOneDrive()
    {
        var (kontoA, kontoB) = (Konto("a").Konto, Konto("b").Konto);
        var (a, b) = (Geraet("PC", kontoA), Geraet("Handy", kontoB));
        await a.Tresor.Anlegen("Müller & Söhne: 50%", Testgeraet.Passwort);
        a.Buchen("eins");
        await kontoA.Anmelden(Ende);
        var ordner = await kontoA.OrdnerFuer(a.Tresor.Aktueller!);
        Assert.Matches("^Müller   Söhne  50 \\([0-9a-f]{8}\\)$", ordner);
        await a.Tresor.SpeicherortSetzen(kontoA.Kennung(ordner));
        Assert.True(a.Tresor.Aktueller!.NutztOneDrive);
        Assert.Equal(Abgleichergebnis.Hochgeladen, (await a.Tresor.Abgleichen()).Ergebnis);
        Assert.Equal([ordner + "/buch.dbx"], _server.Dateien.Keys);

        // Jedes Gerät hat seine eigene Anmeldung, der falsche Server kennt immer nur die letzte.
        await kontoB.Anmelden(Ende);
        Assert.Equal([ordner], await kontoB.Ordner());
        var eintrag = await b.Tresor.VomSpeicherortHolen(kontoB.Kennung(ordner));
        await b.Tresor.Oeffnen(eintrag.Id, Testgeraet.Passwort);
        Assert.Equal(a.Texte(), b.Texte());
        b.Buchen("zwei");
        Assert.Equal(Abgleichergebnis.Hochgeladen, (await b.Tresor.Abgleichen()).Ergebnis);

        await kontoA.Anmelden(Ende);
        Assert.Equal(Abgleichergebnis.Heruntergeladen, (await a.Tresor.Abgleichen()).Ergebnis);
        Assert.Contains(a.Texte(), t => t.Contains("zwei", StringComparison.Ordinal));
        Assert.Equal(Abgleichergebnis.Aktuell, (await a.Tresor.Abgleichen()).Ergebnis);

        a.Buchen("drei");
        await a.Tresor.Abgleichen();
        b.Buchen("vier");
        await kontoB.Anmelden(Ende);
        Assert.Equal(Abgleichergebnis.Konflikt, (await b.Tresor.Abgleichen()).Ergebnis);
        await b.Tresor.KonfliktLoesen(Konfliktwahl.EigenenBehalten);
        Assert.Contains(_server.Dateien.Keys, d => d.StartsWith(ordner + "/backups/", StringComparison.Ordinal));
        Assert.DoesNotContain(_server.Dateien.Keys, d => d.Contains("buch.neu-", StringComparison.Ordinal));
    }

    [Fact]
    public async Task VieleBelegeBremsenDasSynchronisierenNicht()
    {
        var konto = Konto("a").Konto;
        var g = Geraet("PC", konto);
        await g.Tresor.Anlegen("Firma", Testgeraet.Passwort);
        await konto.Anmelden(Ende);
        var ordner = await konto.OrdnerFuer(g.Tresor.Aktueller!);
        await g.Tresor.SpeicherortSetzen(konto.Kennung(ordner));
        var erster = g.Belege.Ablegen([1, 2, 3]);
        await g.Tresor.Abgleichen();
        for (var i = 0; i < 30_000; i++) _server.Dateien[$"{ordner}/belege/{Guid.NewGuid():N}.bin"] = [1];
        await g.Tresor.BelegePflegen(30, gleich: true, abbruch: Ende);

        _server.Aufrufe.Clear();
        g.Belege.Ablegen([4]);
        g.Buchen("eins");
        Assert.Equal(Abgleichergebnis.Hochgeladen, (await g.Tresor.Abgleichen()).Ergebnis);
        Assert.InRange(_server.Aufrufe.Count, 1, 25);
        Assert.DoesNotContain(_server.Aufrufe, a => a.Contains("belege:/children", StringComparison.Ordinal));
        Assert.Equal([1, 2, 3], g.Belege.Lesen(erster.Id, erster.Pruefsumme));
    }

    [Fact]
    public async Task OrdnerVerhaeltSichWieJederAndere()
    {
        var (konto, _) = Konto();
        await konto.Anmelden(Ende);
        var ort = new OneDriveOrdner(konto, "Büro & Co");
        Assert.True(await ort.Erreichbar());
        Assert.Empty(await ort.Auflisten("belege"));
        Assert.Null(await ort.Lesen("fehlt"));
        // Kleiner, genau und über der Grenze für stückweises Hochladen.
        foreach (var groesse in new[] { 0, 10, OneDriveOrdner.Stueck, OneDriveOrdner.Stueck + 1, 2 * OneDriveOrdner.Stueck + 77 })
        {
            var daten = RandomNumberGenerator.GetBytes(groesse);
            await ort.Schreiben("belege/x#1.teil", new MemoryStream(daten));
            await using var zurueck = await ort.Lesen("belege/x#1.teil");
            var ziel = new MemoryStream();
            await zurueck!.CopyToAsync(ziel, Ende);
            Assert.Equal(daten, ziel.ToArray());
        }
        foreach (var ersetztNicht in new[] { false, true })
        {
            _server.ErsetztNicht = ersetztNicht;
            await ort.Schreiben("belege/neu", new MemoryStream([1]));
            await ort.Schreiben("belege/ziel", new MemoryStream([2]));
            await ort.Umbenennen("belege/neu", "ziel");
            Assert.Equal([1], _server.Dateien["Büro & Co/belege/ziel"]);
            Assert.DoesNotContain("neu", await ort.Auflisten("belege"));
        }
        await ort.Loeschen("belege/ziel");
        await ort.Loeschen("belege/ziel");
        for (var i = 0; i < 5; i++) await ort.Schreiben("viele/" + i, new MemoryStream([1]));
        _server.Seitengroesse = 2;
        Assert.Equal(5, (await ort.Auflisten("viele")).Count);
        Assert.Empty(await ort.Auflisten(""));
    }

    [Fact]
    public async Task AnmeldungWirdErneuertUndIhrEndeErklaert()
    {
        var (konto, _) = Konto();
        await konto.Anmelden(Ende);
        Assert.DoesNotContain(_server.Erneuerung, Encoding.Latin1.GetString(File.ReadAllBytes(Path.Combine(_ordner, "a", "onedrive.bin"))));
        var ort = new OneDriveOrdner(konto, "x");
        _server.Zugriff = "abgelaufen";
        Assert.True(await ort.Erreichbar());
        // Nach einem Neustart reicht die gespeicherte Anmeldung.
        var (spaeter, _) = Konto();
        Assert.True(spaeter.Angemeldet);
        Assert.Empty(await spaeter.Ordner());

        _server.Ueberlastet = 2;
        Assert.True(await new OneDriveOrdner(spaeter, "x").Erreichbar());
        _server.Offline = true;
        Assert.False(await new OneDriveOrdner(spaeter, "x").Erreichbar());
        await Assert.ThrowsAsync<FachlicherFehler>(() => spaeter.Ordner());
        _server.Offline = false;

        Assert.False(spaeter.AnmeldungAbgelaufen); // Ohne Netz ist sie nicht abgelaufen.
        (_server.Zugriff, _server.Erneuerung) = ("weg", "widerrufen");
        Assert.Contains("neu an", (await Assert.ThrowsAsync<FachlicherFehler>(() => new OneDriveOrdner(spaeter, "x").Erreichbar())).Message);
        Assert.True(spaeter.AnmeldungAbgelaufen);
        await spaeter.Anmelden(Ende);
        Assert.False(spaeter.AnmeldungAbgelaufen);
        Assert.True(await new OneDriveOrdner(spaeter, "x").Erreichbar());
        spaeter.Abmelden();
        Assert.False(spaeter.Angemeldet);
        await Assert.ThrowsAsync<FachlicherFehler>(() => spaeter.Ordner());
    }

    [Fact]
    public async Task UntergeschobeneAntwortenZaehlenNicht()
    {
        var (konto, geraet) = Konto();
        geraet.Antwort = _ => new("de.ownledger.app://anmeldung/?code=einmal&state=falsch");
        await Assert.ThrowsAsync<FachlicherFehler>(() => konto.Anmelden(Ende));
        geraet.Antwort = a => new(_server.Anmelden(a).AbsoluteUri.Replace("code=einmal", "error=access_denied"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => konto.Anmelden(Ende));
        Assert.False(konto.Angemeldet);
        Assert.Empty(_server.Aufrufe);
        Assert.False(Konto(clientId: "").Konto.Verfuegbar);
    }

    [Fact]
    public async Task EmpfaengerAmPcNimmtNurDieRueckkehr()
    {
        using var browser = new HttpClient();
        Task? surfen = null;
        var antwort = await Ruecksprung.Abwarten(ziel => new("https://anmeldung.example/?zurueck=" + Uri.EscapeDataString(ziel)), adresse =>
        {
            var ziel = Uri.UnescapeDataString(adresse.Query["?zurueck=".Length..]);
            surfen = Task.Run(async () =>
            {
                Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(ziel + "/favicon.ico", Ende)).StatusCode);
                Assert.Contains("Fertig", await browser.GetStringAsync(ziel + "/?code=abc&state=1", Ende));
            });
        }, TestContext.Current.CancellationToken);
        await surfen!;
        Assert.Equal("?code=abc&state=1", antwort.Query);

        using var abbruch = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Ruecksprung.Abwarten(z => new(z), _ => { }, abbruch.Token));
    }
}
