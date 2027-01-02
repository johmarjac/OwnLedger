using OwnLedger.Application.Tresor;

namespace OwnLedger.Storage.Tests;

public sealed class AbbruchTests : IDisposable
{
    private static CancellationToken Ende => TestContext.Current.CancellationToken;
    private readonly string _ordner = Directory.CreateTempSubdirectory("ownledger").FullName;
    private readonly Wackelkontakt _ort;
    private readonly Testgeraet _geraet;

    public AbbruchTests()
    {
        _ort = new(new Dateiordner(_ordner));
        _geraet = new("PC", _ort);
    }

    public void Dispose()
    {
        _geraet.Dispose();
        Directory.Delete(_ordner, true);
    }

    [Fact]
    public async Task AbgebrochenesHochladenGehtSpaeterWeiter()
    {
        await _geraet.Tresor.Anlegen("x", Testgeraet.Passwort);
        await _geraet.Tresor.SpeicherortSetzen("ort");
        await _geraet.Tresor.Abgleichen();
        for (var i = 0; i < 4; i++) _geraet.Belege.Ablegen(new byte[1000 + i]);
        _geraet.Buchen("eins");
        using var abbruch = new CancellationTokenSource();
        var (stand, geschrieben) = (new Uebertragung(abbruch.Token), 0);
        _ort.BeimSchreiben = p =>
        {
            if (p.StartsWith("belege", StringComparison.Ordinal) && ++geschrieben == 3) abbruch.Cancel();
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _geraet.Tresor.Abgleichen(uebertragung: stand));
        Assert.Equal(("Belege werden hochgeladen", 2, 4), (stand.Stand!.Was, stand.Stand.Fertig, stand.Stand.Gesamt));
        Assert.InRange(stand.Stand.Bytes, 2000, stand.Stand.GesamtBytes);
        Assert.Equal(["eins"], _geraet.Texte().TakeLast(1));

        // Die schon übertragenen Belege gehen kein zweites Mal hinaus.
        (_ort.BeimSchreiben, geschrieben) = (p => { if (p.StartsWith("belege", StringComparison.Ordinal)) geschrieben++; }, 0);
        Assert.Equal(Abgleichergebnis.Hochgeladen, (await _geraet.Tresor.Abgleichen()).Ergebnis);
        Assert.Equal(2, geschrieben);
        Assert.Equal(4, (await _ort.Groessen("belege", Ende)).Keys.Count(n => n.EndsWith(".bin", StringComparison.Ordinal)));
        Assert.Equal(Abgleichergebnis.Aktuell, (await _geraet.Tresor.Abgleichen()).Ergebnis);
    }

    [Fact]
    public async Task AbgebrochenesHolenHinterlaesstKeinenHalbenTresor()
    {
        await _geraet.Tresor.Anlegen("x", Testgeraet.Passwort);
        await _geraet.Tresor.SpeicherortSetzen("ort");
        await _geraet.Tresor.Abgleichen();
        using var handy = new Testgeraet("Handy", _ort);
        using var abbruch = new CancellationTokenSource();
        _ort.BeimLesen = abbruch.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => handy.Tresor.VomSpeicherortHolen("ort", new(abbruch.Token)));
        Assert.Empty(handy.Tresor.Vorhandene());
        Assert.NotNull(await handy.Tresor.VomSpeicherortHolen("ort"));
    }

    private sealed class Ordner(string wurzel) : ISpeicherortAnbieter
    {
        public Task<ISpeicherort?> Oeffnen(string kennung) => Task.FromResult<ISpeicherort?>(new Dateiordner(Directory.CreateDirectory(Path.Combine(wurzel, kennung)).FullName));
    }

    [Fact]
    public async Task UmzugZuEinemAnderenSpeicherortNimmtAllesMit()
    {
        using var pc = new Testgeraet("PC", anbieter: new Ordner(_ordner));
        using var handy = new Testgeraet("Handy", anbieter: new Ordner(_ordner));
        await pc.Tresor.Anlegen("x", Testgeraet.Passwort);
        await pc.Tresor.SpeicherortSetzen("alt");
        var beleg = pc.Belege.Ablegen([1, 2, 3]);
        pc.Buchen("eins");
        await pc.Tresor.Abgleichen();
        await handy.Tresor.Oeffnen((await handy.Tresor.VomSpeicherortHolen("alt")).Id, Testgeraet.Passwort);

        // Das Handy zieht zuerst um, obwohl der Beleg bisher nur am alten Ort und auf dem PC liegt.
        await handy.Tresor.SpeicherortSetzen(null);
        await handy.Tresor.SpeicherortSetzen("neu");
        Assert.Equal(Abgleichergebnis.Hochgeladen, (await handy.Tresor.Abgleichen()).Ergebnis);
        handy.Buchen("zwei");
        await handy.Tresor.Abgleichen();
        await pc.Tresor.SpeicherortSetzen(null);
        await pc.Tresor.SpeicherortSetzen("neu");
        // Am neuen Ort kennt die App keinen gemeinsamen Stand. Sie überschreibt nichts, sondern fragt.
        Assert.Equal(Abgleichergebnis.Konflikt, (await pc.Tresor.Abgleichen()).Ergebnis);
        await pc.Tresor.KonfliktLoesen(Konfliktwahl.AnderenUebernehmen);
        Assert.Equal(handy.Texte(), pc.Texte());
        Directory.Delete(Path.Combine(_ordner, "alt"), true);
        using var neu = new Testgeraet("Neu", anbieter: new Ordner(_ordner));
        await neu.Tresor.Oeffnen((await neu.Tresor.VomSpeicherortHolen("neu")).Id, Testgeraet.Passwort);
        Assert.Equal([1, 2, 3], neu.Belege.Lesen(beleg.Id, beleg.Pruefsumme));
    }
}
