using OwnLedger.Application;
using OwnLedger.Application.Tresor;
using OwnLedger.Storage.Cloud;

namespace OwnLedger.Storage.Tests;

/// <summary>
/// Prüft gegen echte Server. Läuft nur, wenn die Umgebungsvariablen gesetzt sind, zum Beispiel
/// OWNLEDGER_SFTP="server=127.0.0.1;port=2222;benutzer=test;passwort=…;ordner=OwnLedger".
/// Google braucht OWNLEDGER_GOOGLE="an=1", den Clientschlüssel (docs/GoogleDrive.md) und jemanden, der sich im Browser anmeldet.
/// </summary>
public sealed class EchteServerTests : IAsyncDisposable
{
    private static CancellationToken Ende => TestContext.Current.CancellationToken;
    private readonly string _ordner = Directory.CreateTempSubdirectory("ownledger").FullName;
    private readonly Browsergeraet _geraet = new();

    private readonly List<string> _googleOrdner = [];

    public async ValueTask DisposeAsync()
    {
        try { if (_googleOrdner.Count > 0) await TestordnerLoeschen(); }
        finally { Directory.Delete(_ordner, true); }
    }

    /// <summary>Löscht in Google Drive nur, was dieser Test angelegt hat.</summary>
    private async Task TestordnerLoeschen()
    {
        using var konto = (GoogleKonto)Konto("google", "a");
        if (await konto.HauptordnerId(anlegen: false, default) is not { } haupt) return;
        var tests = (await konto.Kinder(haupt)).Where(k => _googleOrdner.Contains(k.Name)).Select(k => k.Id).ToList();
        foreach (var id in tests) await Loeschen(id);
        if ((await konto.Kinder(haupt)).Count == 0) await Loeschen(haupt);

        async Task Loeschen(string id)
        {
            using var antwort = await konto.Senden(HttpMethod.Delete, $"{GoogleKonto.Api}/{id}");
            await konto.Pruefen(antwort);
        }
    }

    private static Dictionary<string, string> Angaben(string anbieter)
    {
        var werte = Environment.GetEnvironmentVariable("OWNLEDGER_" + anbieter.ToUpperInvariant());
        Assert.SkipWhen(werte is null, "Kein Server angegeben.");
        var angaben = werte!.Split(';').Select(t => t.Split('=', 2)).ToDictionary(t => t[0], t => t[1]);
        if (angaben.Remove("schluesseldatei", out var datei)) angaben["schluessel"] = File.ReadAllText(datei);
        return angaben;
    }

    private Cloudkonto Konto(string anbieter, string ordner)
    {
        var ablage = new Datenordner(Directory.CreateDirectory(Path.Combine(_ordner, ordner)).FullName);
        return anbieter switch
        {
            "google" => new GoogleKonto(GoogleZugang.Registriert, _geraet, ablage, TimeProvider.System),
            "nextcloud" => new NextcloudKonto(_geraet, ablage, TimeProvider.System),
            "s3" => new S3Konto(_geraet, ablage, TimeProvider.System),
            "ftp" or "ftpoffen" => new FtpKonto(_geraet, ablage, TimeProvider.System),
            _ => new SftpKonto(_geraet, ablage, TimeProvider.System),
        };
    }

    [Theory]
    [InlineData("google")]
    [InlineData("nextcloud")]
    [InlineData("s3")]
    [InlineData("sftp")]
    [InlineData("sftpschluessel")]
    [InlineData("ftp")]
    [InlineData("ftpoffen")]
    public async Task AnbieterFunktioniertVonAnfangBisEnde(string anbieter)
    {
        var angaben = Angaben(anbieter);
        // Die Anmeldeseite öffnet, wer den Test ausführt.
        _geraet.Geoeffnet = a => Environment.GetEnvironmentVariable("OWNLEDGER_BROWSER") is { } datei
            ? File.WriteAllTextAsync(datei, a.AbsoluteUri, Ende)
            : Task.Run(() => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(a.AbsoluteUri) { UseShellExecute = true })?.Dispose(), Ende);
        var konto = Konto(anbieter, "a");
        using var _ = (IDisposable)konto;
        if (anbieter is "sftp" or "ftp" or "sftpschluessel")
        {
            var unbekannt = await Assert.ThrowsAsync<ServerUnbekanntException>(() => konto.Anmelden(angaben, Ende));
            Assert.False(konto.Angemeldet);
            await Assert.ThrowsAnyAsync<Exception>(() => konto.Anmelden(new Dictionary<string, string>(angaben) { [ServerUnbekanntException.Feld] = "SHA256:falsch" }, Ende));
            angaben[ServerUnbekanntException.Feld] = unbekannt.Fingerabdruck;
        }
        await konto.Anmelden(angaben, Ende);
        Assert.False(konto.AnmeldungAbgelaufen);
        var name = $"Büro & Co #1 (Test {Guid.NewGuid():N})";
        if (anbieter == "google") _googleOrdner.Add(name);
        await Ortspruefung.Alles(konto.Ort(name), 9_000_000);
        Assert.Contains(name, await konto.Ordner());

        // Zwei Geräte mit demselben Konto, das zweite nach einem Neustart mit der gespeicherten Anmeldung.
        var zweites = Konto(anbieter, "a");
        using var __ = (IDisposable)zweites;
        using var pc = new Testgeraet("PC", anbieter: new Speicherorte(new KeinOrdner(), [konto]));
        using var handy = new Testgeraet("Handy", anbieter: new Speicherorte(new KeinOrdner(), [zweites]));
        await pc.Tresor.Anlegen("Müller & Söhne", Testgeraet.Passwort);
        var ordner = await konto.OrdnerFuer(pc.Tresor.Aktueller!);
        if (anbieter == "google") _googleOrdner.Add(ordner);
        await pc.Tresor.SpeicherortSetzen(konto.Kennung(ordner));
        var belege = Enumerable.Range(0, 12).Select(i => pc.Belege.Ablegen(new byte[50_000 + i])).ToList();
        pc.Buchen("eins");
        var stand = new Uebertragung(Ende);
        Assert.Equal(Abgleichergebnis.Hochgeladen, (await pc.Tresor.Abgleichen(uebertragung: stand)).Ergebnis);
        Assert.Equal(stand.Stand!.GesamtBytes, stand.Stand.Bytes);

        var eintrag = await handy.Tresor.VomSpeicherortHolen(zweites.Kennung(ordner));
        await handy.Tresor.Oeffnen(eintrag.Id, Testgeraet.Passwort);
        Assert.Equal(new byte[50_003], handy.Belege.Lesen(belege[3].Id, belege[3].Pruefsumme));
        handy.Buchen("zwei");
        Assert.Equal(Abgleichergebnis.Hochgeladen, (await handy.Tresor.Abgleichen()).Ergebnis);
        Assert.Equal(Abgleichergebnis.Heruntergeladen, (await pc.Tresor.Abgleichen()).Ergebnis);
        Assert.Equal(handy.Texte(), pc.Texte());
        pc.Buchen("drei");
        handy.Buchen("vier");
        await pc.Tresor.Abgleichen();
        Assert.Equal(Abgleichergebnis.Konflikt, (await handy.Tresor.Abgleichen()).Ergebnis);
        await handy.Tresor.KonfliktLoesen(Konfliktwahl.AnderenUebernehmen);
        Assert.Equal(pc.Texte(), handy.Texte());
    }
}
