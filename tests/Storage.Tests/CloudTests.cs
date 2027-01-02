using System.Net;
using OwnLedger.Application;
using OwnLedger.Application.Tresor;
using OwnLedger.Storage.Cloud;

namespace OwnLedger.Storage.Tests;

public sealed class CloudTests : IDisposable
{
    private static CancellationToken Ende => TestContext.Current.CancellationToken;
    private readonly string _ordner = Directory.CreateTempSubdirectory("ownledger").FullName;
    private readonly Browsergeraet _geraet = new();

    public void Dispose() => Directory.Delete(_ordner, true);

    private NextcloudKonto Nextcloud(FalscheNextcloud server)
    {
        _geraet.Geoeffnet = _ => { server.Erlaubt = true; return Task.CompletedTask; };
        return new(_geraet, new(_ordner), TimeProvider.System, new(() => server));
    }

    private S3Konto S3(FalscherS3 server) => new(_geraet, new(_ordner), TimeProvider.System, new(() => server));

    private GoogleKonto Google(FalschesGoogleDrive server)
    {
        _geraet.Antwort = server.Anmelden;
        return new(new("app-1", "app-geheim", () => server), _geraet, new(_ordner), TimeProvider.System);
    }

    private static Dictionary<string, string> Wolke(string server = "wolke.example/wolke/") => new() { ["server"] = server };
    private static Dictionary<string, string> Eimer(string kennung = "SCHLUESSEL", string bucket = "eimer", string region = "eu-central-1") =>
        new() { ["server"] = "https://s3.example", ["region"] = region, ["bucket"] = bucket, ["kennung"] = kennung, ["geheimnis"] = "geheim" };

    [Fact]
    public async Task NextcloudVerhaeltSichWieJederOrt()
    {
        var server = new FalscheNextcloud();
        using var konto = Nextcloud(server);
        await konto.Anmelden(Wolke(), Ende);
        Assert.Equal("https://wolke.example/wolke", konto.Vorgaben["server"]);
        Assert.DoesNotContain("geheim-1", File.ReadAllText(Path.Combine(_ordner, "nextcloud.bin")));
        Assert.Empty(await konto.Ordner());
        await Ortspruefung.Alles(konto.Ort("Büro & Co #1"));
        Assert.Equal(["Büro & Co #1"], await konto.Ordner());
        Assert.Contains("OwnLedger/Büro & Co #1/haupt", server.Dateien.Keys);

        var ort = konto.Ort("x");
        server.Stattdessen = a => a.Method == HttpMethod.Put ? new(HttpStatusCode.InsufficientStorage) : null;
        Assert.Contains("kein Platz", (await Assert.ThrowsAsync<FachlicherFehler>(() => ort.Schreiben("a", new MemoryStream([1]), Ende))).Message);
        server.Stattdessen = null;
        server.Offline = true;
        Assert.False(await ort.Erreichbar(Ende));
        Assert.False(konto.AnmeldungAbgelaufen);
        server.Offline = false;
        server.Passwort = "widerrufen";
        await Assert.ThrowsAsync<FachlicherFehler>(() => ort.Erreichbar(Ende));
        Assert.True(konto.AnmeldungAbgelaufen);
        await konto.Anmelden(konto.Vorgaben, Ende);
        Assert.False(konto.AnmeldungAbgelaufen);
        Assert.True(await ort.Erreichbar(Ende));
    }

    [Fact]
    public async Task NextcloudSchicktNiemandenZuEinemAnderenServer()
    {
        using var konto = Nextcloud(new() { Anmeldeseite = "https://boese.example/login" });
        Assert.Contains("boese.example", (await Assert.ThrowsAsync<FachlicherFehler>(() => konto.Anmelden(Wolke(), Ende))).Message);
        Assert.Contains("https", (await Assert.ThrowsAsync<FachlicherFehler>(() => konto.Anmelden(Wolke("http://wolke.example"), Ende))).Message);
        Assert.False(konto.Angemeldet);
    }

    [Fact]
    public async Task S3VerhaeltSichWieJederOrt()
    {
        var server = new FalscherS3();
        using var konto = S3(server);
        Assert.Contains("Schlüssel stimmt nicht", (await Assert.ThrowsAsync<FachlicherFehler>(() => konto.Anmelden(Eimer("FALSCH"), Ende))).Message);
        Assert.Contains("Bucket gibt es nicht", (await Assert.ThrowsAsync<FachlicherFehler>(() => konto.Anmelden(Eimer(bucket: "anderer"), Ende))).Message);
        Assert.Contains("Region", (await Assert.ThrowsAsync<FachlicherFehler>(() => konto.Anmelden(Eimer(region: ""), Ende))).Message);
        Assert.False(konto.Angemeldet);
        await konto.Anmelden(Eimer(), Ende);
        Assert.DoesNotContain("geheimnis", konto.Vorgaben.Keys);
        await Ortspruefung.Alles(konto.Ort("Büro & Co (1)"));
        Assert.Equal(["Büro & Co (1)"], await konto.Ordner());

        var ort = konto.Ort("x");
        for (var i = 0; i < 5; i++) await ort.Schreiben("belege/" + i, new MemoryStream([1]), Ende);
        server.Seitengroesse = 2;
        Assert.Equal(5, (await ort.Groessen("belege", Ende)).Count);

        // Ein Fehler beim Kopieren kommt mit Status 200. Das Original muss dann bleiben.
        server.Stattdessen = a => a.Headers.Contains("x-amz-copy-source") ? FalscherS3.Fehler("InternalError", HttpStatusCode.OK) : null;
        await Assert.ThrowsAsync<IOException>(() => ort.Umbenennen("belege/0", "ziel"));
        server.Stattdessen = null;
        Assert.Equal(5, (await ort.Groessen("belege", Ende)).Count);

        // Ein verschwundener Bucket darf nicht aussehen wie eine fehlende Datei.
        server.Stattdessen = _ => FalscherS3.Fehler("NoSuchBucket", HttpStatusCode.NotFound);
        await Assert.ThrowsAsync<IOException>(() => ort.Lesen("buch", Ende));
    }

    [Theory]
    [InlineData("https://s3.eu-central-1.amazonaws.com", "eu-central-1")]
    [InlineData("https://abc.r2.cloudflarestorage.com", "auto")]
    [InlineData("https://minio.example", "us-east-1")]
    public async Task S3ErkenntDieRegion(string adresse, string region)
    {
        var server = new FalscherS3 { Region = region };
        using var konto = S3(server);
        await konto.Anmelden(new Dictionary<string, string>(Eimer(region: "")) { ["server"] = adresse }, Ende);
        Assert.True(konto.Angemeldet);
    }

    [Fact]
    public async Task GoogleVerhaeltSichWieJederOrt()
    {
        var server = new FalschesGoogleDrive();
        using var konto = Google(server);
        await konto.Anmelden(null, Ende);
        Assert.Empty(await konto.Ordner());
        await Ortspruefung.Alles(konto.Ort("Peter's \\ Büro"), GoogleOrdner.Stueck, GoogleOrdner.Stueck + 1, 2 * GoogleOrdner.Stueck + 77);
        Assert.Equal(["Peter's \\ Büro"], await konto.Ordner());
        // Auch beim gleichzeitigen Hochladen entsteht jeder Ordner nur einmal.
        Assert.Equal(server.Dateien.Count(d => d.IstOrdner), server.Dateien.Where(d => d.IstOrdner).Select(d => (d.Eltern, d.Name)).Distinct().Count());

        server.Zugriff = "z2"; // Das alte Token gilt nicht mehr, das Erneuern schon.
        Assert.True(await konto.Ort("x").Erreichbar(Ende));
        server.Stattdessen = _ => FalscherServer.Text("""{"error":{"errors":[{"reason":"storageQuotaExceeded"}]}}""", HttpStatusCode.Forbidden);
        Assert.Contains("voll", (await Assert.ThrowsAsync<FachlicherFehler>(() => konto.Ort("x").Schreiben("a", new MemoryStream([1]), Ende))).Message);
    }

    [Fact]
    public async Task GoogleKommtMitGleichenNamenZurecht()
    {
        var server = new FalschesGoogleDrive { Seitengroesse = 2 };
        using var konto = Google(server);
        await konto.Anmelden(null, Ende);
        var haupt = server.Anlegen("OwnLedger", "root", ordner: true);
        var tresor = server.Anlegen("x", haupt.Id, ordner: true);
        server.Anlegen("x", haupt.Id, ordner: true); // Zugleich von einem anderen Gerät angelegt, der ältere gilt.
        Assert.Equal(["x"], await konto.Ordner());
        var ort = konto.Ort("x");
        server.Anlegen("buch", tresor.Id, inhalt: [1]);
        server.Anlegen("neu", tresor.Id, inhalt: [2]);
        var fremd = server.Anlegen("buch", tresor.Id, inhalt: [3, 3]); // Jünger als unsere neue Fassung.
        Assert.Equal(2, (await ort.Groessen("", Ende))["buch"]);
        await ort.Umbenennen("neu", "buch");
        // Der ältere Stand ist weg, der jüngere eines anderen Geräts bleibt und gilt.
        Assert.Equal([2, 3], server.Dateien.Where(d => d.Name == "buch").Select(d => (int)d.Inhalt[0]));
        Assert.Contains(fremd, server.Dateien);
    }

    [Fact]
    public async Task GoogleNutztAufAndroidDieAnmeldungDesSystems()
    {
        var server = new FalschesGoogleDrive();
        using var konto = Google(server);
        var abgelehnte = new List<string?>();
        _geraet.GoogleToken = (name, abgelehnt) =>
        {
            Assert.Equal("konto-1", name);
            if (abgelehnt is not null) { abgelehnte.Add(abgelehnt); server.Zugriff = "z2"; }
            return abgelehnt is null ? "z1" : "z2";
        };
        await konto.Anmelden(null, Ende);
        Assert.True(konto.Angemeldet);
        server.Zugriff = "z2";
        Assert.True(await konto.Ort("x").Erreichbar(Ende));
        Assert.Equal(["z1"], abgelehnte);
        _geraet.GoogleToken = (_, _) => null; // Der Benutzer hat den Zugriff bei Google entzogen.
        await Assert.ThrowsAsync<FachlicherFehler>(() => konto.Ort("x").Erreichbar(Ende));
        Assert.True(konto.AnmeldungAbgelaufen);
    }

    [Fact]
    public void OhneKennungGibtEsKeinGoogleDrive() => Assert.False(new GoogleKonto(new("", ""), _geraet, new(_ordner), TimeProvider.System).Verfuegbar);
}
