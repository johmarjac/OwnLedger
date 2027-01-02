using OwnLedger.Application;
using OwnLedger.Application.Tresor;
using OwnLedger.Storage.Cloud;

namespace OwnLedger.Storage.Tests;

/// <summary>
/// Prüft gegen echte Server. Läuft nur, wenn die Umgebungsvariablen gesetzt sind, zum Beispiel
/// OWNLEDGER_SFTP="server=127.0.0.1;port=2222;benutzer=test;passwort=…;ordner=OwnLedger".
/// </summary>
public sealed class EchteServerTests : IDisposable
{
    private static CancellationToken Ende => TestContext.Current.CancellationToken;
    private readonly string _ordner = Directory.CreateTempSubdirectory("ownledger").FullName;
    private readonly Browsergeraet _geraet = new();

    public void Dispose() => Directory.Delete(_ordner, true);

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
            "nextcloud" => new NextcloudKonto(_geraet, ablage, TimeProvider.System),
            "s3" => new S3Konto(_geraet, ablage, TimeProvider.System),
            "ftp" or "ftpoffen" => new FtpKonto(_geraet, ablage, TimeProvider.System),
            _ => new SftpKonto(_geraet, ablage, TimeProvider.System),
        };
    }

    [Theory]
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
        _geraet.Geoeffnet = a => File.WriteAllTextAsync(Environment.GetEnvironmentVariable("OWNLEDGER_BROWSER")!, a.AbsoluteUri, Ende);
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
        await Ortspruefung.Alles(konto.Ort(name), 9_000_000);
        Assert.Contains(name, await konto.Ordner());

        // Zwei Geräte mit demselben Konto, das zweite nach einem Neustart mit der gespeicherten Anmeldung.
        var zweites = Konto(anbieter, "a");
        using var __ = (IDisposable)zweites;
        using var pc = new Testgeraet("PC", anbieter: new Speicherorte(new KeinOrdner(), [konto]));
        using var handy = new Testgeraet("Handy", anbieter: new Speicherorte(new KeinOrdner(), [zweites]));
        await pc.Tresor.Anlegen("Müller & Söhne", Testgeraet.Passwort);
        var ordner = await konto.OrdnerFuer(pc.Tresor.Aktueller!);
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
