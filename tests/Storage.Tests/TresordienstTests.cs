using System.Text;
using OwnLedger.Application;
using OwnLedger.Application.Tresor;

namespace OwnLedger.Storage.Tests;

public sealed class TresordienstTests : IDisposable
{
    private readonly string _gemeinsam = Directory.CreateTempSubdirectory("ownledger").FullName;
    private readonly List<Testgeraet> _geraete = [];

    public void Dispose()
    {
        foreach (var g in _geraete) g.Dispose();
        Directory.Delete(_gemeinsam, true);
    }

    private Testgeraet Geraet(string name, ISpeicherort? ort = null, TimeProvider? uhr = null)
    {
        var geraet = new Testgeraet(name, ort ?? new Dateiordner(_gemeinsam), uhr);
        _geraete.Add(geraet);
        return geraet;
    }

    private async Task<(Testgeraet A, Testgeraet B)> ZweiGeraete(ISpeicherort? ortA = null)
    {
        var a = Geraet("A", ortA);
        await a.Tresor.Anlegen("Firma", Testgeraet.Passwort);
        a.Buchen("eins");
        await a.Tresor.SpeicherortSetzen("x");
        Assert.Equal(Abgleichergebnis.Hochgeladen, (await a.Tresor.Abgleichen()).Ergebnis);
        var b = Geraet("B");
        var eintrag = await b.Tresor.VomSpeicherortHolen("x");
        await b.Tresor.Oeffnen(eintrag.Id, Testgeraet.Passwort);
        Assert.Equal(Abgleichergebnis.Aktuell, (await b.Tresor.Abgleichen()).Ergebnis);
        Assert.Equal(["eins"], b.Texte());
        return (a, b);
    }

    [Fact]
    public async Task AnlegenSperrenOeffnen()
    {
        var g = Geraet("A");
        var wiederherstellung = await g.Tresor.Anlegen(" Firma ", Testgeraet.Passwort);
        g.Buchen("eins");
        var schluessel = g.Tresor.DatenschluesselFuerGeraet();
        await g.Tresor.Sperren();
        Assert.Equal(Tresorzustand.Gesperrt, g.Tresor.Zustand);
        Assert.Throws<InvalidOperationException>(() => g.Texte());
        var id = Assert.Single(g.Tresor.Vorhandene(), e => e.Name == "Firma").Id;
        await Assert.ThrowsAsync<FalscherSchluesselException>(() => g.Tresor.Oeffnen(id, "falsches Passwort"));
        Assert.Equal(Tresorzustand.Gesperrt, g.Tresor.Zustand);
        foreach (var oeffnen in new Func<Task>[] { () => g.Tresor.Oeffnen(id, Testgeraet.Passwort), () => g.Tresor.OeffnenMitWiederherstellung(id, wiederherstellung), () => g.Tresor.OeffnenMitDatenschluessel(id, schluessel) })
        {
            await oeffnen();
            Assert.Equal(["eins"], g.Texte());
            await g.Tresor.Sperren();
        }
    }

    [Fact]
    public async Task PasswortwechselGiltNachDemNeustart()
    {
        var g = Geraet("A");
        await g.Tresor.Anlegen("Firma", Testgeraet.Passwort);
        await g.Tresor.PasswortAendern("Neues Passwort 2");
        await g.Tresor.PasswortPruefen("Neues Passwort 2");
        await Assert.ThrowsAsync<FalscherSchluesselException>(() => g.Tresor.PasswortPruefen(Testgeraet.Passwort));
        var id = g.Tresor.Aktueller!.Id;
        await g.Tresor.Sperren();
        await Assert.ThrowsAsync<FalscherSchluesselException>(() => g.Tresor.Oeffnen(id, Testgeraet.Passwort));
        await g.Tresor.Oeffnen(id, "Neues Passwort 2");
    }

    [Fact]
    public async Task BelegKommtBitgenauZurueckUndSchaedenWerdenGemeldet()
    {
        var g = Geraet("A");
        await g.Tresor.Anlegen("Firma", Testgeraet.Passwort);
        var original = Encoding.UTF8.GetBytes("%PDF GEHEIMERBELEG" + new string('x', 200_000));
        var beleg = g.Belege.Ablegen(original);
        var zweiter = g.Belege.Ablegen(original);
        Assert.Equal(original, g.Belege.Lesen(beleg.Id, beleg.Pruefsumme));
        var dateien = Directory.GetFiles(g.Ordner, "*.bin", SearchOption.AllDirectories).Where(p => p.Contains("belege")).ToArray();
        Assert.All(dateien, d => Assert.Equal(-1, File.ReadAllBytes(d).AsSpan().IndexOf("GEHEIMERBELEG"u8)));

        string Pfad(Guid id) => dateien.Single(d => d.Contains(id.ToString("N")));
        var bytes = File.ReadAllBytes(Pfad(beleg.Id));
        bytes[1000] ^= 1;
        File.WriteAllBytes(Pfad(beleg.Id), bytes);
        Assert.Throws<BelegBeschaedigtException>(() => g.Belege.Lesen(beleg.Id, beleg.Pruefsumme));
        // Zwei gültige Dateien vertauscht: auch das fällt auf.
        File.Copy(Pfad(zweiter.Id), Pfad(beleg.Id), overwrite: true);
        Assert.Throws<BelegBeschaedigtException>(() => g.Belege.Lesen(beleg.Id, beleg.Pruefsumme));

        var fehlt = Guid.NewGuid();
        Assert.Throws<BelegFehltException>(() => g.Belege.Lesen(fehlt, ""));
        var pruefung = g.Belege.Pruefen(new Dictionary<Guid, string> { [beleg.Id] = beleg.Pruefsumme, [fehlt] = "00" });
        Assert.Equal([fehlt], pruefung.Fehlend);
        Assert.Equal([beleg.Id], pruefung.Beschaedigt);
        Assert.Equal([zweiter.Id], pruefung.Verwaist);
    }

    [Fact]
    public async Task AenderungenWandernZwischenGeraeten()
    {
        var (a, b) = await ZweiGeraete();
        b.Buchen("zwei");
        var beleg = b.Belege.Ablegen([1, 2, 3]);
        Assert.Equal(Abgleichergebnis.Hochgeladen, (await b.Tresor.Abgleichen()).Ergebnis);
        var ersetzt = 0;
        a.Tresor.DatenErsetzt += (_, _) => ersetzt++;
        Assert.Equal(Abgleichergebnis.Heruntergeladen, (await a.Tresor.Abgleichen()).Ergebnis);
        Assert.Equal(["eins", "zwei"], a.Texte());
        Assert.Equal([1, 2, 3], a.Belege.Lesen(beleg.Id, beleg.Pruefsumme));
        Assert.Equal(1, ersetzt);
        Assert.Equal(Abgleichergebnis.Aktuell, (await a.Tresor.Abgleichen()).Ergebnis);
        Assert.Equal(Abgleichergebnis.Aktuell, (await b.Tresor.Abgleichen()).Ergebnis);
        Assert.All(Directory.GetFiles(_gemeinsam, "*", SearchOption.AllDirectories), d => Assert.Equal(-1, File.ReadAllBytes(d).AsSpan().IndexOf("eins"u8)));
    }

    [Theory]
    [InlineData(Konfliktwahl.EigenenBehalten)]
    [InlineData(Konfliktwahl.AnderenUebernehmen)]
    public async Task KonfliktBehaeltBeideFassungen(Konfliktwahl wahl)
    {
        var (a, b) = await ZweiGeraete();
        a.Buchen("von A");
        b.Buchen("von B");
        var beleg = a.Belege.Ablegen([7]);
        await a.Tresor.Abgleichen();
        var konflikt = await b.Tresor.Abgleichen();
        Assert.Equal(Abgleichergebnis.Konflikt, konflikt.Ergebnis);
        Assert.Equal("A", konflikt.Anderer!.Geraet);
        Assert.Equal(["eins", "von B"], b.Texte());
        Assert.Equal(Abgleichergebnis.Aktuell, (await a.Tresor.Abgleichen()).Ergebnis);

        await b.Tresor.KonfliktLoesen(wahl);
        var (gewinner, verlierer) = wahl == Konfliktwahl.EigenenBehalten ? ("von B", "von A") : ("von A", "von B");
        Assert.Equal(["eins", gewinner], b.Texte());
        Assert.Equal([7], b.Belege.Lesen(beleg.Id, beleg.Pruefsumme));
        await a.Tresor.Abgleichen();
        Assert.Equal(["eins", gewinner], a.Texte());

        // Die unterlegene Fassung ist noch da, auf dem Gerät und am Speicherort.
        Assert.Single(Directory.GetFiles(Path.Combine(_gemeinsam, "backups")));
        await b.Tresor.SicherungWiederherstellen(b.Tresor.Sicherungen().First(s => s.Anlass == "konflikt").Datei);
        Assert.Equal(["eins", verlierer], b.Texte());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AbbruchAnJederStelleZerstoertNichts(bool halbeDatei, bool umbenennenNichtAtomar)
    {
        var ort = new Wackelkontakt(new Dateiordner(_gemeinsam));
        var (a, b) = await ZweiGeraete(ort);
        var fertig = false;
        for (var schritte = 0; !fertig; schritte++)
        {
            a.Buchen("Änderung " + schritte);
            a.Belege.Ablegen([(byte)schritte]);
            (ort.HalbeDatei, ort.UmbenennenNichtAtomar, ort.SchritteBisAusfall) = (halbeDatei, umbenennenNichtAtomar, schritte);
            try { fertig = (await a.Tresor.Abgleichen()).Ergebnis == Abgleichergebnis.Hochgeladen; }
            catch (FachlicherFehler) { }
            ort.SchritteBisAusfall = int.MaxValue;

            // Ein anderes Gerät sieht immer einen vollständigen Stand, den alten oder den neuen.
            var ergebnis = (await b.Tresor.Abgleichen()).Ergebnis;
            Assert.True(ergebnis is Abgleichergebnis.Aktuell or Abgleichergebnis.Heruntergeladen, ergebnis.ToString());
            Assert.Contains("eins", b.Texte());
            Assert.Empty(b.Datenbank.Pruefen());

            // Und das eigene Gerät kommt ohne Konflikt wieder in den Tritt.
            var danach = (await a.Tresor.Abgleichen()).Ergebnis;
            Assert.True(danach is Abgleichergebnis.Aktuell or Abgleichergebnis.Hochgeladen, $"Schritt {schritte}: {danach}");
            await b.Tresor.Abgleichen();
            Assert.Equal(a.Texte(), b.Texte());
            Assert.True(schritte < 20);
        }
    }

    [Fact]
    public async Task HalbeHauptdateiWirdNieUebernommen()
    {
        var (a, b) = await ZweiGeraete();
        b.Buchen("zwei");
        await b.Tresor.Abgleichen();
        var pfad = Path.Combine(_gemeinsam, "buch.dbx");
        var ganz = File.ReadAllBytes(pfad);
        foreach (var laenge in new[] { 0, 5, 100, ganz.Length / 2, ganz.Length - 1 })
        {
            File.WriteAllBytes(pfad, ganz[..laenge]);
            Assert.Contains("unvollständig", (await Assert.ThrowsAsync<FachlicherFehler>(() => a.Tresor.Abgleichen())).Message);
            Assert.Equal(["eins"], a.Texte());
        }
        File.WriteAllBytes(pfad, ganz);
        Assert.Equal(Abgleichergebnis.Heruntergeladen, (await a.Tresor.Abgleichen()).Ergebnis);
    }

    [Fact]
    public async Task GefaelschterStandWirdAbgelehnt()
    {
        var (a, b) = await ZweiGeraete();
        b.Buchen("zwei");
        await b.Tresor.Abgleichen();
        var pfad = Path.Combine(_gemeinsam, "buch.dbx");
        var bytes = File.ReadAllBytes(pfad);
        // Gerätename im lesbaren Teil austauschen, ohne den Schlüssel zu kennen.
        bytes[bytes.AsSpan().IndexOf("\"Geraet\":\"B\""u8) + 10] = (byte)'C';
        File.WriteAllBytes(pfad, bytes);
        Assert.Contains("verändert", (await Assert.ThrowsAsync<FachlicherFehler>(() => a.Tresor.Abgleichen())).Message);
        Assert.Equal(["eins"], a.Texte());
    }

    [Fact]
    public async Task AnderesGeraetSpeichertWaehrendDesHochladens()
    {
        var ort = new Wackelkontakt(new Dateiordner(_gemeinsam));
        var (a, b) = await ZweiGeraete(ort);
        a.Buchen("von A");
        b.Buchen("von B");
        ort.NachSchreiben = async () => Assert.Equal(Abgleichergebnis.Hochgeladen, (await b.Tresor.Abgleichen()).Ergebnis);
        Assert.Contains("anderes Gerät", (await Assert.ThrowsAsync<FachlicherFehler>(() => a.Tresor.Abgleichen())).Message);
        Assert.Equal(Abgleichergebnis.Konflikt, (await a.Tresor.Abgleichen()).Ergebnis);
        Assert.Equal(["eins", "von A"], a.Texte());
        Assert.Equal(["eins", "von B"], b.Texte());
    }

    [Fact]
    public async Task BuchungWaehrendDesHerunterladensGehtNichtVerloren()
    {
        var ort = new Wackelkontakt(new Dateiordner(_gemeinsam));
        var (a, b) = await ZweiGeraete(ort);
        b.Buchen("von B");
        await b.Tresor.Abgleichen();
        ort.BeimAuflisten = () => a.Buchen("dazwischen");
        try { await a.Tresor.Abgleichen(); } catch (FachlicherFehler) { }
        var sicherungen = a.Tresor.Sicherungen();
        Assert.True(a.Texte().Contains("dazwischen") || sicherungen.Count > 0);
        if (!a.Texte().Contains("dazwischen"))
        {
            await a.Tresor.SicherungWiederherstellen(sicherungen[0].Datei);
            Assert.Contains("dazwischen", a.Texte());
        }
    }

    [Fact]
    public async Task VerschwundenerStandWirdNichtStillNeuAngelegt()
    {
        var (a, _) = await ZweiGeraete();
        File.Delete(Path.Combine(_gemeinsam, "buch.dbx"));
        Assert.Equal(Abgleichergebnis.Verschwunden, (await a.Tresor.Abgleichen()).Ergebnis);
        Assert.False(File.Exists(Path.Combine(_gemeinsam, "buch.dbx")));
        Assert.Equal(Abgleichergebnis.Hochgeladen, (await a.Tresor.Abgleichen(verschwundenenNeuAnlegen: true)).Ergebnis);
    }

    [Fact]
    public async Task FremderTresorImOrdnerWirdNichtUeberschrieben()
    {
        await ZweiGeraete();
        var fremd = Geraet("C");
        await fremd.Tresor.Anlegen("Andere Firma", Testgeraet.Passwort);
        await fremd.Tresor.SpeicherortSetzen("x");
        Assert.Contains("anderer Tresor", (await Assert.ThrowsAsync<FachlicherFehler>(() => fremd.Tresor.Abgleichen())).Message);
    }

    [Fact]
    public async Task FehlenderOrdnerIstNurNichtErreichbar()
    {
        var g = Geraet("A", new Dateiordner(Path.Combine(_gemeinsam, "gibt es nicht")));
        await g.Tresor.Anlegen("Firma", Testgeraet.Passwort);
        Assert.Equal(Abgleichergebnis.KeinSpeicherort, (await g.Tresor.Abgleichen()).Ergebnis);
        await g.Tresor.SpeicherortSetzen("x");
        Assert.Equal(Abgleichergebnis.NichtErreichbar, (await g.Tresor.Abgleichen()).Ergebnis);
    }

    [Fact]
    public async Task ExportLaesstSichAufAnderemGeraetWiederherstellen()
    {
        var a = Geraet("A");
        var wiederherstellung = await a.Tresor.Anlegen("Firma", Testgeraet.Passwort);
        a.Buchen("eins");
        var beleg = a.Belege.Ablegen([1, 2, 3]);
        using var datei = new MemoryStream();
        await a.Tresor.Exportieren(datei);
        a.Buchen("nach dem Export");

        var b = Geraet("B");
        var eintrag = await b.Tresor.Importieren(new MemoryStream(datei.ToArray()));
        await b.Tresor.OeffnenMitWiederherstellung(eintrag.Id, wiederherstellung);
        Assert.Equal(["eins"], b.Texte());
        Assert.Equal([1, 2, 3], b.Belege.Lesen(beleg.Id, beleg.Pruefsumme));

        // Auf dem alten Gerät überschreibt derselbe Import nichts.
        await a.Tresor.Importieren(new MemoryStream(datei.ToArray()));
        Assert.Equal(["eins", "nach dem Export"], a.Texte());
        await a.Tresor.SicherungWiederherstellen(Assert.Single(a.Tresor.Sicherungen(), s => s.Anlass == "import").Datei);
        Assert.Equal(["eins"], a.Texte());

        foreach (var kaputt in new[] { [], new byte[100], datei.ToArray()[..^500] })
            await Assert.ThrowsAsync<FachlicherFehler>(() => b.Tresor.Importieren(new MemoryStream(kaputt)));
    }

    [Fact]
    public async Task SicherungBehaeltDasAktuellePasswort()
    {
        var g = Geraet("A");
        await g.Tresor.Anlegen("Firma", Testgeraet.Passwort);
        g.Buchen("eins");
        var sicherung = await g.Tresor.Sichern("automatisch");
        g.Buchen("zwei");
        await g.Tresor.PasswortAendern("Neues Passwort 2");
        await g.Tresor.SicherungWiederherstellen(sicherung.Datei);
        Assert.Equal(["eins"], g.Texte());
        await g.Tresor.PasswortPruefen("Neues Passwort 2");
        await Assert.ThrowsAsync<FachlicherFehler>(() => g.Tresor.SicherungWiederherstellen("../kopf.bin"));
    }

    [Fact]
    public async Task AufraeumenBehaeltJuengereUndMonatsstaende()
    {
        var uhr = new Testuhr(new(2025, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var g = Geraet("A", uhr: uhr);
        await g.Tresor.Anlegen("Firma", Testgeraet.Passwort);
        for (var tag = 0; tag < 400; tag++)
        {
            uhr.Jetzt = uhr.Jetzt.AddDays(1);
            await g.Tresor.Sichern(tag == 350 ? "konflikt" : "automatisch");
        }
        var rest = g.Tresor.Sicherungen();
        Assert.InRange(rest.Count, 20, 26);
        Assert.True(rest.Take(7).Select(s => (uhr.Jetzt - s.Zeit).Days).SequenceEqual(Enumerable.Range(0, 7)));
        Assert.Contains(rest, s => s.Anlass == "konflikt");
        Assert.Contains(rest, s => (uhr.Jetzt - s.Zeit).TotalDays > 300);
    }

    [Fact]
    public async Task EntfernenLoeschtNurDenLokalenBestand()
    {
        var (a, _) = await ZweiGeraete();
        var id = a.Tresor.Aktueller!.Id;
        await Assert.ThrowsAsync<InvalidOperationException>(() => a.Tresor.VomGeraetEntfernen(id));
        await a.Tresor.Sperren();
        await a.Tresor.VomGeraetEntfernen(id);
        Assert.Empty(a.Tresor.Vorhandene());
        Assert.True(File.Exists(Path.Combine(_gemeinsam, "buch.dbx")));
    }
}
