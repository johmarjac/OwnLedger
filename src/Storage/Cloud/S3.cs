using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using OwnLedger.Application;
using OwnLedger.Application.Tresor;

namespace OwnLedger.Storage.Cloud;

/// <summary>Speicher mit S3-Schnittstelle: AWS, Hetzner, Wasabi, Cloudflare R2, MinIO und andere. Aufrufe sind mit Signature Version 4 unterschrieben.</summary>
public sealed class S3Konto(IGeraet geraet, Datenordner ordner, TimeProvider uhr, S3Konto.Zugang? zugang = null) : Cloudkonto("s3", "S3-Speicher", geraet, ordner), IDisposable
{
    public sealed record Zugang(Func<HttpMessageHandler>? Netz);

    internal const string Hauptordner = "OwnLedger/";
    internal Netz Netz { get; } = new("S3-Speicher", zugang?.Netz, uhr);

    public override string Hinweis => "Für AWS, Hetzner, Wasabi, Cloudflare R2, MinIO und andere. Lege beim Anbieter einen Bucket und einen Zugriffsschlüssel an, der nur diesen Bucket lesen und beschreiben darf. Die Dateien liegen darin unter „OwnLedger“.";
    public override IReadOnlyList<Anmeldefeld> Felder { get; } =
    [
        new("server", "Adresse (Endpunkt)", "https://s3.eu-central-1.amazonaws.com"), new("region", "Region, falls dein Anbieter eine nennt", "eu-central-1", Pflicht: false), new("bucket", "Bucket"),
        new("kennung", "Zugriffsschlüssel (Access Key)"), new("geheimnis", "Geheimer Schlüssel (Secret Key)", Geheim: true),
    ];
    public override IReadOnlyDictionary<string, string> Vorgaben => Angemeldet && Anmeldung() is var d ? new Dictionary<string, string> { ["server"] = d.Server, ["region"] = d.Region, ["bucket"] = d.Bucket, ["kennung"] = d.Kennung } : base.Vorgaben;

    private sealed record Daten(string Server, string Region, string Bucket, string Kennung, string Geheimnis);

    private Daten Anmeldung() => Gemerkt().Split('\n') is [var server, var region, var bucket, var kennung, var geheimnis] ? new(server, region, bucket, kennung, geheimnis) : throw Abgelaufen();

    public override async Task Anmelden(IReadOnlyDictionary<string, string>? eingaben, CancellationToken abbruch)
    {
        string Wert(string feld) => eingaben?.GetValueOrDefault(feld)?.Trim() ?? "";
        var bucket = Wert("bucket").Trim('/');
        if (bucket.Length == 0 || bucket.Contains('/')) throw new FachlicherFehler("Bitte gib nur den Namen des Buckets ein.");
        var server = Netz.Serveradresse(Wert("server"));
        var daten = new Daten(server.AbsoluteUri.TrimEnd('/'), Wert("region") is { Length: > 0 } region ? region : RegionAus(server.Host), bucket, Wert("kennung"), Wert("geheimnis"));
        try
        {
            using var antwort = await Senden(daten, HttpMethod.Get, "", [("list-type", "2"), ("max-keys", "1"), ("prefix", Hauptordner)], null, abbruch);
            await Pruefen(antwort, beimAnmelden: true);
        }
        catch (IOException e) { throw new FachlicherFehler("Der S3-Speicher ist nicht erreichbar. Bitte prüfe die Adresse und deine Internetverbindung.", e); }
        Merken(string.Join('\n', daten.Server, daten.Region, daten.Bucket, daten.Kennung, daten.Geheimnis));
    }

    /// <summary>AWS und viele andere nennen die Region in der Adresse: s3.eu-central-1.amazonaws.com. Sonst genügt fast immer der Vorgabewert.</summary>
    private static string RegionAus(string rechner) => rechner.Split('.') is ["s3", var region, _, _, ..] ? region : rechner.EndsWith(".r2.cloudflarestorage.com", StringComparison.Ordinal) ? "auto" : "us-east-1";

    internal Task<HttpResponseMessage> Senden(HttpMethod art, string schluessel, (string, string)[]? abfrage = null, Action<HttpRequestMessage>? ergaenzen = null, CancellationToken abbruch = default) =>
        Senden(Anmeldung(), art, schluessel, abfrage ?? [], ergaenzen, abbruch);

    private Task<HttpResponseMessage> Senden(Daten daten, HttpMethod art, string schluessel, (string Name, string Wert)[] abfrage, Action<HttpRequestMessage>? ergaenzen, CancellationToken abbruch)
    {
        var suche = string.Join('&', abfrage.Select(a => Uri.EscapeDataString(a.Name) + "=" + Uri.EscapeDataString(a.Wert)).Order(StringComparer.Ordinal));
        var adresse = new Uri($"{daten.Server}/{daten.Bucket}{(schluessel.Length == 0 ? "" : "/" + Maskiert(schluessel))}{(suche.Length == 0 ? "" : "?" + suche)}");
        return Netz.Senden(() =>
        {
            var anfrage = new HttpRequestMessage(art, adresse);
            ergaenzen?.Invoke(anfrage);
            Unterschreiben(anfrage, daten, suche);
            return anfrage;
        }, abbruch);
    }

    private void Unterschreiben(HttpRequestMessage anfrage, Daten daten, string suche)
    {
        var zeit = uhr.GetUtcNow().UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        // Den Inhalt schützt TLS, und er ist ohnehin verschlüsselt und mit Prüfsummen versehen.
        anfrage.Mit("x-amz-date", zeit).Mit("x-amz-content-sha256", "UNSIGNED-PAYLOAD");
        var adresse = anfrage.RequestUri!;
        var koepfe = anfrage.Headers.Where(k => k.Key.StartsWith("x-amz-", StringComparison.OrdinalIgnoreCase)).Select(k => (Name: k.Key.ToLowerInvariant(), Wert: string.Join(',', k.Value).Trim()))
            .Append((Name: "host", Wert: adresse.Authority)).OrderBy(k => k.Name, StringComparer.Ordinal).ToList();
        var namen = string.Join(';', koepfe.Select(k => k.Name));
        var bereich = $"{zeit[..8]}/{daten.Region}/s3/aws4_request";
        var anfragetext = $"{anfrage.Method.Method}\n{adresse.AbsolutePath}\n{suche}\n{string.Concat(koepfe.Select(k => $"{k.Name}:{k.Wert}\n"))}\n{namen}\nUNSIGNED-PAYLOAD";
        var text = $"AWS4-HMAC-SHA256\n{zeit}\n{bereich}\n{Hex(SHA256.HashData(Encoding.UTF8.GetBytes(anfragetext)))}";
        var schluessel = Encoding.UTF8.GetBytes("AWS4" + daten.Geheimnis);
        foreach (var teil in bereich.Split('/')) schluessel = HMACSHA256.HashData(schluessel, Encoding.UTF8.GetBytes(teil));
        anfrage.Mit("Authorization", $"AWS4-HMAC-SHA256 Credential={daten.Kennung}/{bereich}, SignedHeaders={namen}, Signature={Hex(HMACSHA256.HashData(schluessel, Encoding.UTF8.GetBytes(text)))}");
    }

    private static string Hex(byte[] bytes) => Convert.ToHexStringLower(bytes);

    /// <summary>Pfad für Kopien, mit dem Bucket davor.</summary>
    internal string Kopierquelle(string schluessel) => "/" + Anmeldung().Bucket + "/" + Maskiert(schluessel);

    /// <summary>Alles unter einem Vorsatz, Ordner nur mit ihrem Namen.</summary>
    internal async Task<(List<(string Name, long Groesse)> Dateien, List<string> Ordner)> Auflisten(string vorsatz, CancellationToken abbruch = default)
    {
        var (dateien, unterordner, weiter) = (new List<(string, long)>(), new List<string>(), (string?)null);
        do
        {
            (string, string)[] abfrage = [("list-type", "2"), ("delimiter", "/"), ("prefix", vorsatz), .. weiter is null ? Array.Empty<(string, string)>() : [("continuation-token", weiter)]];
            using var antwort = await Senden(HttpMethod.Get, "", abfrage, null, abbruch);
            await Pruefen(antwort);
            var liste = Xml(await Netz.Inhalt(antwort, abbruch))?.Root ?? throw new IOException("Der S3-Speicher hat unerwartet geantwortet.");
            string? Feld(XElement e, string name) => e.Elements().FirstOrDefault(k => k.Name.LocalName == name)?.Value;
            foreach (var e in liste.Elements())
                if (e.Name.LocalName == "Contents" && Feld(e, "Key") is { } schluessel && schluessel.Length > vorsatz.Length) dateien.Add((schluessel[vorsatz.Length..], long.TryParse(Feld(e, "Size"), CultureInfo.InvariantCulture, out var g) ? g : -1));
                else if (e.Name.LocalName == "CommonPrefixes" && Feld(e, "Prefix") is { } praefix) unterordner.Add(praefix[vorsatz.Length..].TrimEnd('/'));
            weiter = Feld(liste, "IsTruncated") == "true" ? Feld(liste, "NextContinuationToken") : null;
        } while (weiter is not null);
        return (dateien, unterordner);
    }

    protected override async Task<IEnumerable<string>> Tresorordner() => (await Auflisten(Hauptordner)).Ordner;

    internal override ISpeicherort Ort(string tresorordner) => new S3Ordner(this, tresorordner);

    private static XDocument? Xml(byte[] inhalt)
    {
        try { return XDocument.Load(new MemoryStream(inhalt)); }
        catch (System.Xml.XmlException) { return null; }
    }

    internal static string? Fehlercode(byte[] inhalt) => Xml(inhalt)?.Root is { Name.LocalName: "Error" } fehler ? fehler.Elements().FirstOrDefault(e => e.Name.LocalName == "Code")?.Value ?? "unbekannt" : null;

    internal async Task Pruefen(HttpResponseMessage antwort, bool beimAnmelden = false)
    {
        if (antwort.IsSuccessStatusCode) return;
        var code = Fehlercode(await Netz.Inhalt(antwort)) ?? ((int)antwort.StatusCode).ToString(CultureInfo.InvariantCulture);
        Fehlerprotokoll.Vermerk("S3-Speicher meldet " + code);
        throw code switch
        {
            "InvalidAccessKeyId" or "SignatureDoesNotMatch" or "InvalidToken" or "ExpiredToken" => beimAnmelden ? new FachlicherFehler("Der Zugriffsschlüssel oder der geheime Schlüssel stimmt nicht.") : Abgelaufen(),
            "AuthorizationHeaderMalformed" or "IllegalLocationConstraintException" => new FachlicherFehler("Die Region passt nicht zum Bucket. Bitte prüfe sie."),
            "PermanentRedirect" or "301" or "307" => new FachlicherFehler("Der Bucket liegt unter einer anderen Adresse oder Region. Bitte prüfe beides."),
            "NoSuchBucket" => new FachlicherFehler("Diesen Bucket gibt es nicht."),
            "AccessDenied" or "403" => new FachlicherFehler("Der S3-Speicher verweigert den Zugriff. Der Schlüssel muss den Bucket auflisten, lesen, beschreiben und darin löschen dürfen."),
            "RequestTimeTooSkewed" => new FachlicherFehler("Die Uhr dieses Geräts geht falsch. Bitte stelle sie."),
            "QuotaExceeded" or "XMinioStorageFull" or "507" => new FachlicherFehler("Der S3-Speicher ist voll. Auf diesem Gerät ist alles gespeichert."),
            _ => new IOException($"Der S3-Speicher meldet einen Fehler ({code})."),
        };
    }

    public void Dispose() => Netz.Dispose();
}

internal sealed class S3Ordner(S3Konto konto, string ordner) : ISpeicherort
{
    public string Name => "S3-Speicher, " + ordner;
    public int Gleichzeitig => 4;

    public async Task<bool> Erreichbar(CancellationToken abbruch = default)
    {
        try
        {
            using var antwort = await konto.Senden(HttpMethod.Get, "", [("list-type", "2"), ("max-keys", "1"), ("prefix", Schluessel(""))], null, abbruch);
            await konto.Pruefen(antwort);
            return true;
        }
        catch (IOException) { return false; }
    }

    public async Task<IReadOnlyDictionary<string, long>> Groessen(string unterordner, CancellationToken abbruch = default) =>
        (await konto.Auflisten(Schluessel(unterordner.Length == 0 ? "" : unterordner + "/"), abbruch)).Dateien.ToDictionary(d => d.Name, d => d.Groesse);

    public async Task<Stream?> Lesen(string pfad, CancellationToken abbruch = default)
    {
        var antwort = await konto.Senden(HttpMethod.Get, Schluessel(pfad), null, null, abbruch);
        try
        {
            if (antwort.StatusCode == HttpStatusCode.NotFound)
            {
                // Auch ein gelöschter Bucket antwortet so. Das darf nicht wie eine fehlende Datei aussehen.
                if (S3Konto.Fehlercode(await konto.Netz.Inhalt(antwort, abbruch)) == "NoSuchBucket") throw new IOException("Den Bucket gibt es nicht mehr.");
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

    public async Task Schreiben(string pfad, Stream inhalt, CancellationToken abbruch = default)
    {
        using var antwort = await konto.Senden(HttpMethod.Put, Schluessel(pfad), null, a => a.Content = Netz.Hochladen(inhalt, 0, inhalt.Length), abbruch);
        await konto.Pruefen(antwort);
    }

    /// <summary>S3 kennt kein Umbenennen. Die Kopie ersetzt das Ziel in einem Schritt, erst danach verschwindet das Original.</summary>
    public async Task Umbenennen(string pfad, string neuerName)
    {
        var ziel = pfad.Contains('/') ? pfad[..(pfad.IndexOf('/') + 1)] + neuerName : neuerName;
        using (var antwort = await konto.Senden(HttpMethod.Put, Schluessel(ziel), null, a => a.Mit("x-amz-copy-source", konto.Kopierquelle(Schluessel(pfad)))))
        {
            await konto.Pruefen(antwort);
            // Ein Fehler während des Kopierens kommt mit dem Status 200.
            if (S3Konto.Fehlercode(await konto.Netz.Inhalt(antwort)) is { } fehler) throw new IOException($"Der S3-Speicher meldet einen Fehler ({fehler}).");
        }
        await Loeschen(pfad);
    }

    public async Task Loeschen(string pfad)
    {
        using var antwort = await konto.Senden(HttpMethod.Delete, Schluessel(pfad));
        if (antwort.StatusCode != HttpStatusCode.NotFound) await konto.Pruefen(antwort);
    }

    private string Schluessel(string pfad) => S3Konto.Hauptordner + ordner + "/" + pfad;
}
