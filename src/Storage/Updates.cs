using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OwnLedger.Application;
using OwnLedger.Application.Tresor;

namespace OwnLedger.Storage;

/// <param name="Schluessel">Öffentlicher Schlüssel, mit dem jede Veröffentlichung unterschrieben sein muss.</param>
/// <param name="Netz">Ersetzt die Verbindung in Tests.</param>
public sealed record Updatequelle(Uri Liste, string Dateien, string Schluessel, Func<HttpMessageHandler>? Netz = null)
{
    /// <summary>Gehört zum selben Schlüssel, mit dem auch die Android-App signiert ist. Siehe docs/Signaturschluessel.md.</summary>
    public static readonly Updatequelle GitHub = new(
        new("https://api.github.com/repos/johmarjac/OwnLedger/releases?per_page=10"), "https://github.com/johmarjac/OwnLedger/releases/download/",
        "MIICIjANBgkqhkiG9w0BAQEFAAOCAg8AMIICCgKCAgEA1uCkxGcvpJRH1m3JR0Nn1xQSizuBcZWTws0UwrP3uwx8/Gf6Jnz5ubNmGBu7vnGq9PnX1SoWAyY7KJR8PkmjpAqnuHQYh1iJOC3UEHn1mYcpG8p+stjobWwAo4VxM8l0xpf0cw+qqghBWbNQ24IpBpQQXuXuzBvhe4dM+hl1yqTQEfWJZHo7X1twJKYzmbUZOdMkSvECk9kzHm0e5hoAh2/AfERn61wFcaIS1xs1W21jvCtfoD4bRHvNU8cH1F6HchbMT1r2LCmJ0BVC5PPX8jjvp2V7ngO2xHsw8qNAdUEsKm6wwraRtMUnKmtINIsCOHaLzD2gcn/G6Mf6tQ5cLVa11eDtyzKu5hz0XdxhRmyBxttcUkr8eU7+Fb0u6Yfsv7m5wOJwQJNyeE8zwmsQtiwhKtwvnF7PWL2rVHMS9iL1ddnCWQSxvIqhTU/GeJraf2xf8FmdSTbsv7Zq2IJnbW28wGU7grcjBoaMR5qxMZ7BljIE/qn9fe0UtkNWSeLsGnaetMmvRrbeFe6N9Ygp4rCjAxsu2MpVKWiK/ljAkLCtLDHFea01kOsADnd95nvZPYjv2qj3FyBQ2K6tMtP9Q3QJS3CxbaghyX8eZgPRaSUftKUCeSFB8OAB6ZmUJMTvgCoSGPVNHh2iCS6Dk160N/kWlCrdmfo1+zViQu74l5MCAwEAAQ==");
}

/// <summary>
/// Updates aus den Veröffentlichungen auf GitHub. Der Anbieter allein genügt nicht als Beweis:
/// Installiert wird nur, was mit dem Schlüssel des Entwicklers unterschrieben ist.
/// </summary>
public sealed class Updates : IUpdates, IDisposable
{
    private const string Summen = "SHA256SUMS", Unterschrift = "SHA256SUMS.sig";
    private const int HoechstensText = 64 * 1024, HoechstensListe = 4 * 1024 * 1024;
    private const long HoechstensDatei = 500L * 1024 * 1024;

    private readonly Updatequelle _quelle;
    private readonly string? _art;
    private readonly string _ordner;
    private readonly Lazy<HttpClient> _netz;
    private readonly SemaphoreSlim _einzeln = new(1, 1);

    public Updates(Updatequelle quelle, IGeraet geraet, Datenordner ordner)
    {
        (_quelle, _art, _ordner) = (quelle, geraet.Updateart, Path.Combine(ordner.Pfad, "updates"));
        _netz = new(() =>
        {
            // Ausdrücklich das Netzteil von .NET, aus denselben Gründen wie bei OneDrive.
            var netz = new HttpClient(quelle.Netz?.Invoke() ?? new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(20) }) { Timeout = TimeSpan.FromMinutes(30) };
            netz.DefaultRequestHeaders.UserAgent.ParseAdd("OwnLedger");
            return netz;
        });
    }

    public bool Moeglich => _art is not null;

    public async Task<Update?> Suchen(Version jetzige, CancellationToken abbruch = default)
    {
        if (_art is null) return null;
        using var liste = JsonDocument.Parse(await Holen(_quelle.Liste, HoechstensListe, abbruch));
        return liste.RootElement.EnumerateArray().Select(Lesen).OfType<Update>().Where(u => u.Version > jetzige).MaxBy(u => u.Version);
    }

    private Update? Lesen(JsonElement eintrag)
    {
        if (eintrag.GetProperty("draft").GetBoolean() || !Version.TryParse(eintrag.GetProperty("tag_name").GetString()?.TrimStart('v'), out var version) || version.Build < 0) return null;
        var dateien = eintrag.GetProperty("assets").EnumerateArray().ToDictionary(a => a.GetProperty("name").GetString()!, a => (Adresse: a.GetProperty("browser_download_url").GetString()!, Groesse: a.GetProperty("size").GetInt64()));
        // Versionen vor 0.7.0 sind noch nicht unterschrieben.
        if (!dateien.TryGetValue(Dateiname(version), out var datei) || !dateien.TryGetValue(Summen, out var summen) || !dateien.TryGetValue(Unterschrift, out var unterschrift)) return null;
        if (new[] { datei, summen, unterschrift }.Any(d => !d.Adresse.StartsWith(_quelle.Dateien, StringComparison.Ordinal))) return null;
        return new(version, datei.Groesse, new(datei.Adresse), new(summen.Adresse), new(unterschrift.Adresse));
    }

    private string Dateiname(Version version) => $"OwnLedger-{version.ToString(3)}-{_art}";

    public async Task<string> Laden(Update update, CancellationToken abbruch = default, Uebertragung? uebertragung = null)
    {
        await _einzeln.WaitAsync(abbruch);
        try
        {
            var erwartet = await Pruefsumme(update, abbruch);
            Directory.CreateDirectory(_ordner);
            var ziel = Path.Combine(_ordner, Dateiname(update.Version));
            if (File.Exists(ziel) && await Stimmt(ziel, erwartet, abbruch)) return ziel;
            Aufraeumen();
            var halb = ziel + ".teil";
            try
            {
                using (var antwort = await _netz.Value.GetAsync(update.Datei, HttpCompletionOption.ResponseHeadersRead, abbruch))
                {
                    antwort.EnsureSuccessStatusCode();
                    await using var quelle = await antwort.Content.ReadAsStreamAsync(abbruch);
                    uebertragung?.Beginnen("Update wird geladen", bytes: update.Groesse);
                    await using var senke = File.Create(halb);
                    await Kopieren(quelle, senke, HoechstensDatei, abbruch, uebertragung);
                }
                if (!await Stimmt(halb, erwartet, abbruch)) throw new FachlicherFehler("Das Update ist beschädigt angekommen. Bitte versuche es noch einmal.");
                File.Move(halb, ziel, overwrite: true);
                return ziel;
            }
            finally { File.Delete(halb); }
        }
        finally { _einzeln.Release(); }
    }

    public void Aufraeumen()
    {
        if (!Directory.Exists(_ordner)) return;
        foreach (var datei in Directory.GetFiles(_ordner)) File.Delete(datei);
    }

    /// <summary>Die unterschriebene Liste nennt den Dateinamen samt Version. So lässt sich auch keine ältere Datei unterschieben.</summary>
    private async Task<byte[]> Pruefsumme(Update update, CancellationToken abbruch)
    {
        var liste = await Holen(update.Pruefsummen, HoechstensText, abbruch);
        var unterschrift = Encoding.ASCII.GetString(await Holen(update.Signatur, HoechstensText, abbruch)).Trim();
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(_quelle.Schluessel), out _);
        var roh = new byte[unterschrift.Length];
        if (!Convert.TryFromBase64String(unterschrift, roh, out var laenge) || !rsa.VerifyData(liste, roh.AsSpan(0, laenge), HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
            throw new FachlicherFehler("Dieses Update trägt keine gültige Unterschrift und wird nicht installiert.");
        var zeile = Encoding.UTF8.GetString(liste).Split('\n').Select(z => z.Trim().Split("  ", 2)).FirstOrDefault(z => z.Length == 2 && z[1] == Dateiname(update.Version));
        return zeile is null ? throw new FachlicherFehler("Zu diesem Update fehlt die Prüfsumme. Es wird nicht installiert.") : Convert.FromHexString(zeile[0]);
    }

    private static async Task<bool> Stimmt(string datei, byte[] erwartet, CancellationToken abbruch)
    {
        await using var inhalt = File.OpenRead(datei);
        return (await SHA256.HashDataAsync(inhalt, abbruch)).AsSpan().SequenceEqual(erwartet);
    }

    private async Task<byte[]> Holen(Uri adresse, int hoechstens, CancellationToken abbruch)
    {
        using var antwort = await _netz.Value.GetAsync(adresse, HttpCompletionOption.ResponseHeadersRead, abbruch);
        antwort.EnsureSuccessStatusCode();
        await using var quelle = await antwort.Content.ReadAsStreamAsync(abbruch);
        using var ziel = new MemoryStream();
        await Kopieren(quelle, ziel, hoechstens, abbruch);
        return ziel.ToArray();
    }

    private static async Task Kopieren(Stream quelle, Stream ziel, long hoechstens, CancellationToken abbruch, Uebertragung? uebertragung = null)
    {
        var puffer = new byte[81920];
        for (int n; (n = await quelle.ReadAsync(puffer, abbruch)) > 0;)
        {
            if ((hoechstens -= n) < 0) throw new InvalidDataException("Die Antwort ist zu groß.");
            await ziel.WriteAsync(puffer.AsMemory(0, n), abbruch);
            uebertragung?.Weiter(n);
        }
    }

    public void Dispose()
    {
        if (_netz.IsValueCreated) _netz.Value.Dispose();
        _einzeln.Dispose();
    }
}
