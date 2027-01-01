using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using OwnLedger.Application;

namespace OwnLedger.Storage.Tests;

public sealed class UpdateTests : IDisposable
{
    private const string Wurzel = "https://github.com/johmarjac/OwnLedger/releases/download/";
    private readonly string _ordner = Directory.CreateTempSubdirectory("ownledger").FullName;
    private readonly RSA _schluessel = RSA.Create(2048);
    private readonly Dictionary<string, byte[]> _netz = [];
    private readonly List<string> _aufrufe = [];

    public void Dispose()
    {
        _schluessel.Dispose();
        Directory.Delete(_ordner, true);
    }

    private sealed class Netz(UpdateTests t) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage anfrage, CancellationToken abbruch)
        {
            Assert.NotEmpty(anfrage.Headers.UserAgent);
            t._aufrufe.Add(anfrage.RequestUri!.AbsoluteUri);
            return Task.FromResult(t._netz.TryGetValue(anfrage.RequestUri.AbsoluteUri, out var inhalt) ? new HttpResponseMessage { Content = new ByteArrayContent(inhalt) } : new(HttpStatusCode.NotFound));
        }
    }

    private sealed class Geraet(string? art) : IGeraet
    {
        private readonly EinfachesGeraet _sonst = new();
        public string? Updateart => art;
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
    }

    private Updates Neu(string? art = "windows.exe") =>
        new(new(new("https://api.github.com/liste"), Wurzel, Convert.ToBase64String(_schluessel.ExportSubjectPublicKeyInfo()), () => new Netz(this)), new Geraet(art), new Datenordner(_ordner));

    /// <summary>Legt eine Veröffentlichung an und liefert ihren Eintrag in der Liste.</summary>
    private string Veroeffentlichen(string version, byte[] inhalt, RSA? schluessel = null, string? summen = null, bool entwurf = false, string wurzel = Wurzel)
    {
        var (ort, name) = ($"{wurzel}v{version}/", $"OwnLedger-{version}-windows.exe");
        var liste = Encoding.UTF8.GetBytes(summen ?? $"{new string('0', 64)}  OwnLedger-{version}-android.apk\r\n{Convert.ToHexStringLower(SHA256.HashData(inhalt))}  {name}\r\n");
        _netz[ort + name] = inhalt;
        _netz[ort + "SHA256SUMS"] = liste;
        _netz[ort + "SHA256SUMS.sig"] = Encoding.ASCII.GetBytes(Convert.ToBase64String((schluessel ?? _schluessel).SignData(liste, HashAlgorithmName.SHA256, RSASignaturePadding.Pss)) + "\r\n");
        string datei(string n, int groesse) => $$"""{"name":"{{n}}","browser_download_url":"{{ort}}{{n}}","size":{{groesse}}}""";
        return $$"""{"tag_name":"v{{version}}","draft":{{(entwurf ? "true" : "false")}},"prerelease":true,"assets":[{{datei(name, inhalt.Length)}},{{datei("SHA256SUMS", 1)}},{{datei("SHA256SUMS.sig", 1)}}]}""";
    }

    private void Liste(params string[] eintraege) => _netz["https://api.github.com/liste"] = Encoding.UTF8.GetBytes("[" + string.Join(",", eintraege) + "]");

    [Fact]
    public async Task NeuesteVersionWirdGefundenGeladenUndGeprueft()
    {
        Liste(Veroeffentlichen("0.9.0", [1]), Veroeffentlichen("0.10.0", [1, 2, 3]), Veroeffentlichen("1.0.0", [4], entwurf: true), """{"tag_name":"v2.0.0","draft":false,"assets":[]}""", """{"tag_name":"irgendwas","draft":false,"assets":[]}""",
            Veroeffentlichen("3.0.0", [5], wurzel: "https://example.org/"));
        using var updates = Neu();
        var update = await updates.Suchen(new(0, 9, 0), TestContext.Current.CancellationToken);
        Assert.Equal(("0.10.0", 3L), (update!.Nummer, update.Groesse));
        Assert.Null(await updates.Suchen(new(0, 10, 0), TestContext.Current.CancellationToken));
        using var ohne = Neu(null);
        Assert.Null(await ohne.Suchen(new(0, 1, 0), TestContext.Current.CancellationToken));

        var datei = await updates.Laden(update, TestContext.Current.CancellationToken);
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(datei, TestContext.Current.CancellationToken));
        // Ein zweites Mal wird nur geprüft, eine veränderte Datei aber neu geholt.
        _aufrufe.Clear();
        Assert.Equal(datei, await updates.Laden(update, TestContext.Current.CancellationToken));
        Assert.DoesNotContain(update.Datei.AbsoluteUri, _aufrufe);
        await File.WriteAllBytesAsync(datei, [9], TestContext.Current.CancellationToken);
        await updates.Laden(update, TestContext.Current.CancellationToken);
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(datei, TestContext.Current.CancellationToken));
        updates.Aufraeumen();
        Assert.False(File.Exists(datei));
    }

    [Theory]
    [InlineData("fremd")]
    [InlineData("inhalt")]
    [InlineData("summen")]
    [InlineData("alt")]
    [InlineData("unsinn")]
    public async Task GefaelschtesWirdAbgelehnt(string wie)
    {
        using var fremd = RSA.Create(2048);
        Liste(Veroeffentlichen("0.9.0", [1, 2, 3], wie == "fremd" ? fremd : null, wie == "alt" ? $"{Convert.ToHexStringLower(SHA256.HashData([1, 2, 3]))}  OwnLedger-0.8.0-windows.exe\n" : null));
        var ort = Wurzel + "v0.9.0/";
        if (wie == "inhalt") _netz[ort + "OwnLedger-0.9.0-windows.exe"] = [1, 2, 4];
        if (wie == "summen") _netz[ort + "SHA256SUMS"] = [.. _netz[ort + "SHA256SUMS"], 10];
        if (wie == "unsinn") _netz[ort + "SHA256SUMS.sig"] = "<html>"u8.ToArray();
        using var updates = Neu();
        var update = await updates.Suchen(new(0, 8, 0), TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<FachlicherFehler>(() => updates.Laden(update!, TestContext.Current.CancellationToken));
        Assert.Empty(Directory.Exists(Path.Combine(_ordner, "updates")) ? Directory.GetFiles(Path.Combine(_ordner, "updates")) : []);
    }

    [Fact]
    public void EingebauterSchluesselIstLesbar()
    {
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(Updatequelle.GitHub.Schluessel), out _);
        Assert.Equal(4096, rsa.KeySize);
    }

    [Fact]
    public async Task LaufendesProgrammWirdErsetzt()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Nur Windows sperrt laufende Programme.");
        var (programm, update) = (Path.Combine(_ordner, "App.exe"), Path.Combine(_ordner, "update"));
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), programm);
        await File.WriteAllTextAsync(update, "neu", TestContext.Current.CancellationToken);
        using var laeuft = Process.Start(new ProcessStartInfo(programm, "-n 60 127.0.0.1") { CreateNoWindow = true, RedirectStandardOutput = true })!;
        try
        {
            Programmtausch.Tauschen(programm, update);
            Assert.Equal("neu", await File.ReadAllTextAsync(programm, TestContext.Current.CancellationToken));
            Assert.False(laeuft.HasExited);
        }
        finally { laeuft.Kill(); await laeuft.WaitForExitAsync(TestContext.Current.CancellationToken); }
        await Programmtausch.Aufraeumen(programm);
        Assert.Equal(["App.exe", "update"], Directory.GetFiles(_ordner).Select(Path.GetFileName).Order());
        Assert.Throws<FachlicherFehler>(() => Programmtausch.Tauschen(programm, update + "-fehlt"));
        Assert.Equal("neu", await File.ReadAllTextAsync(programm, TestContext.Current.CancellationToken));
    }
}
