using System.Text;
using OwnLedger.Application;
using OwnLedger.Application.Buchen;
using OwnLedger.Application.Tresor;
using OwnLedger.Infrastructure.Buchen;

namespace OwnLedger.Storage.Tests;

public sealed class BelegeBeiBedarfTests : IDisposable
{
    private readonly string _gemeinsam = Directory.CreateTempSubdirectory("ownledger").FullName;
    private readonly Testuhr _uhr = new(new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero));
    private readonly List<Testgeraet> _geraete = [];

    public void Dispose()
    {
        foreach (var g in _geraete) g.Dispose();
        Directory.Delete(_gemeinsam, true);
    }

    private static byte[] Inhalt(int nr) => Encoding.ASCII.GetBytes("%PDF-" + nr);
    private static Beleg Aufnehmen(Testgeraet g, int nr) => new Belegverwaltung(g.Datenbank, g.Belege).Aufnehmen(nr + ".pdf", Inhalt(nr));
    private static byte[] Oeffnen(Testgeraet g, Beleg b) => new Belegverwaltung(g.Datenbank, g.Belege).Inhalt(b);
    private string AmOrt(Beleg b) => Path.Combine(_gemeinsam, "belege", b.Id.ToString("N") + ".bin");

    /// <summary>A hat Belege aufgenommen und synchronisiert, B ist neu dazugekommen.</summary>
    private async Task<(Testgeraet A, Testgeraet B, Wackelkontakt Ort, Beleg[] Belege)> NeuesGeraet(int anzahl)
    {
        var ort = new Wackelkontakt(new Dateiordner(_gemeinsam));
        var (a, b) = (new Testgeraet("A", new Dateiordner(_gemeinsam), _uhr), new Testgeraet("B", ort, _uhr));
        _geraete.AddRange([a, b]);
        await a.Tresor.Anlegen("Firma", Testgeraet.Passwort);
        var belege = Enumerable.Range(0, anzahl).Select(i => Aufnehmen(a, i)).ToArray();
        await a.Tresor.SpeicherortSetzen("x");
        await a.Tresor.Abgleichen();
        await b.Tresor.Oeffnen((await b.Tresor.VomSpeicherortHolen("x")).Id, Testgeraet.Passwort);
        Assert.Equal(Abgleichergebnis.Aktuell, (await b.Tresor.Abgleichen()).Ergebnis);
        return (a, b, ort, belege);
    }

    [Fact]
    public async Task NeuesGeraetLaedtBelegeErstBeimOeffnen()
    {
        var (_, b, ort, belege) = await NeuesGeraet(3);
        Assert.Equal((new Belegbestand(3, 0, 0), 0, 0), (b.Tresor.Belegbestand(), ort.Gelesen, ort.Belegabfragen));

        // Mehrere wollen denselben Beleg, geladen wird er einmal.
        var inhalte = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => Oeffnen(b, belege[1]))));
        Assert.All(inhalte, i => Assert.Equal(Inhalt(1), i));
        Assert.Equal((1, 1), (ort.Gelesen, b.Tresor.Belegbestand().Vorhanden));

        ort.Offline = true;
        Assert.Equal(Inhalt(1), Oeffnen(b, belege[1]));
        Assert.Contains("nicht laden", Assert.Throws<FachlicherFehler>(() => Oeffnen(b, belege[2])).Message);
        ort.Offline = false;

        // Halb übertragen: nichts bleibt liegen, später klappt es.
        var ganz = await File.ReadAllBytesAsync(AmOrt(belege[2]), TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(AmOrt(belege[2]), ganz[..^1], TestContext.Current.CancellationToken);
        Assert.Throws<BelegBeschaedigtException>(() => Oeffnen(b, belege[2]));
        await File.WriteAllBytesAsync(AmOrt(belege[2]), ganz, TestContext.Current.CancellationToken);
        Assert.Equal(Inhalt(2), Oeffnen(b, belege[2]));

        File.Delete(AmOrt(belege[0]));
        Assert.Throws<BelegFehltException>(() => Oeffnen(b, belege[0]));
    }

    [Fact]
    public async Task FreigegebenWirdNurWasUnbenutztUndVollstaendigAmOrtLiegt()
    {
        var (a, b, ort, belege) = await NeuesGeraet(4);
        Assert.Equal(4, await b.Tresor.BelegePflegen(null, uebertragung: new(TestContext.Current.CancellationToken)));
        Assert.Equal(4, b.Tresor.Belegbestand().Vorhanden);

        _uhr.Jetzt = _uhr.Jetzt.AddDays(20);
        Oeffnen(b, belege[0]);
        _uhr.Jetzt = _uhr.Jetzt.AddDays(11);
        File.Delete(AmOrt(belege[1]));
        await File.WriteAllBytesAsync(AmOrt(belege[2]), [1, 2, 3], TestContext.Current.CancellationToken);
        var eigener = Aufnehmen(b, 99);
        File.SetLastWriteTimeUtc(Directory.GetFiles(b.Ordner, eigener.Id.ToString("N") + ".bin", SearchOption.AllDirectories).Single(), new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        // Ohne Verbindung wird nichts gelöscht.
        ort.Offline = true;
        await Assert.ThrowsAsync<IOException>(() => b.Tresor.BelegePflegen(30, uebertragung: new(TestContext.Current.CancellationToken)));
        Assert.Equal(5, b.Tresor.Belegbestand().Vorhanden);
        ort.Offline = false;

        await b.Tresor.BelegePflegen(30, uebertragung: new(TestContext.Current.CancellationToken));
        Assert.Equal([true, true, true, false, true], belege.Append(eigener).Select(x => b.Belege.Vorhanden(x.Id)));

        // Was am Ort fehlte oder unvollständig war, kommt mit dem nächsten Synchronisieren wieder hin. Danach darf es weg.
        await b.Tresor.Abgleichen();
        Assert.Equal(5, Directory.GetFiles(Path.Combine(_gemeinsam, "belege"), "*.bin").Length);
        await b.Tresor.BelegePflegen(30, uebertragung: new(TestContext.Current.CancellationToken));
        Assert.Equal(4, b.Tresor.Belegbestand().Vorhanden); // Heute schon verglichen.
        await b.Tresor.BelegePflegen(30, gleich: true, uebertragung: new(TestContext.Current.CancellationToken));
        Assert.Equal([true, false, false, false, false], belege.Append(eigener).Select(x => b.Belege.Vorhanden(x.Id)));
        foreach (var (beleg, nr) in belege.Append(eigener).Zip([0, 1, 2, 3, 99])) Assert.Equal(Inhalt(nr), Oeffnen(b, beleg));

        // Ein Gerät, das alle behält, löscht nie.
        await a.Tresor.BelegePflegen(null, gleich: true, uebertragung: new(TestContext.Current.CancellationToken));
        Assert.Equal(4, a.Tresor.Belegbestand().Vorhanden);
    }

    [Fact]
    public async Task ExportUndTrennenHolenVorherAlles()
    {
        var (_, b, ort, belege) = await NeuesGeraet(3);
        using var datei = new MemoryStream();
        ort.Offline = true;
        Assert.Equal(3, (await Assert.ThrowsAsync<BelegeFehlenException>(() => b.Tresor.Exportieren(datei))).Anzahl);
        Assert.Equal(0, datei.Length);
        Assert.Equal(3, (await Assert.ThrowsAsync<BelegeFehlenException>(() => b.Tresor.SpeicherortSetzen(null))).Anzahl);
        Assert.True(b.Tresor.Aktueller!.HatSpeicherort);
        ort.Offline = false;

        Assert.Equal(0, await b.Tresor.Exportieren(datei));
        var c = new Testgeraet("C");
        _geraete.Add(c);
        await c.Tresor.Oeffnen((await c.Tresor.Importieren(new MemoryStream(datei.ToArray()))).Id, Testgeraet.Passwort);
        Assert.Equal(new Belegbestand(3, 3, c.Tresor.Belegbestand().Bytes), c.Tresor.Belegbestand());

        await b.Tresor.BelegePflegen(0, gleich: true, uebertragung: new(TestContext.Current.CancellationToken));
        _uhr.Jetzt = _uhr.Jetzt.AddDays(2);
        await b.Tresor.BelegePflegen(1, gleich: true, uebertragung: new(TestContext.Current.CancellationToken));
        Assert.Equal(0, b.Tresor.Belegbestand().Vorhanden);
        await b.Tresor.SpeicherortSetzen(null);
        Assert.Equal(3, b.Tresor.Belegbestand().Vorhanden);
        Assert.Equal(Inhalt(2), Oeffnen(b, belege[2]));
    }

    [Fact]
    public async Task SynchronisierenFragtDieBelegeNichtJedesMalAb()
    {
        var (a, b, ort, _) = await NeuesGeraet(30);
        for (var i = 0; i < 5; i++)
        {
            Aufnehmen(b, 100 + i);
            Assert.Equal(Abgleichergebnis.Hochgeladen, (await b.Tresor.Abgleichen()).Ergebnis);
        }
        Assert.Equal(0, ort.Belegabfragen);
        Assert.Equal(35, Directory.GetFiles(Path.Combine(_gemeinsam, "belege"), "*.bin").Length);
        Assert.Equal(Abgleichergebnis.Heruntergeladen, (await a.Tresor.Abgleichen()).Ergebnis);
        Assert.Equal(5, await a.Tresor.BelegePflegen(null, uebertragung: new(TestContext.Current.CancellationToken)));
        Assert.Equal(35, a.Tresor.Belegbestand().Vorhanden);
    }
}
