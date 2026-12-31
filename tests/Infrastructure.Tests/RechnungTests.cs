using System.Diagnostics;
using System.Text;
using OwnLedger.Application;
using OwnLedger.Application.Rechnungen;
using OwnLedger.Domain;
using OwnLedger.Domain.Buchen;
using OwnLedger.Domain.Rechnungen;
using OwnLedger.Domain.Stammdaten;
using OwnLedger.Domain.Steuern;
using OwnLedger.Infrastructure.Rechnungen;

namespace OwnLedger.Infrastructure.Tests;

public class RechnungTests
{
    internal sealed class Geraet : IGeraeteEinstellungen
    {
        public Dictionary<string, string> Werte { get; } = [];
        public string? Lesen(string schluessel) => Werte.GetValueOrDefault(schluessel);
        public void Schreiben(string schluessel, string wert) => Werte[schluessel] = wert;
    }

    private static readonly DateOnly Tag = new(2026, 3, 10);

    private static Rechnungsverwaltung Neu(Testbuch t, Geraet? geraet = null) => new(t.Datenbank, t.Stammdaten, t.Speicher, geraet ?? new(), TimeProvider.System);

    private static long Einrichten(Testbuch t, Besteuerung b = Besteuerung.Regelbesteuerung, string land = "DE", string ustId = "")
    {
        t.Stammdaten.Speichern(new Unternehmen("Muster & Söhne <Test>", "Erika Muster", "Hauptstraße 1", "12345", "Musterstadt", "12/345/67890", "DE123456788", "erika@example.org", "+49 123 456789", "DE89370400440532013000", "COBADEFFXXX", "Commerzbank"));
        t.Stammdaten.Speichern(new Steuerstatus(new(2020, 1, 1), b, Versteuerungsart.Ist, Voranmeldung.Monatlich));
        return t.Stammdaten.Speichern(new Kontakt(0, "Kunde GmbH", true, false, "Abteilung Einkauf", "Nebenweg 2", "54321", "Kundenort", land, ustId, "einkauf@example.com", "", "04011000-12345-34"));
    }

    private static Rechnung Entwurf(Testbuch t, long kunde, Steuerfall fall = Steuerfall.Steuerpflichtig, params Rechnungsposten[] posten) => new(0, Tag, new(2026, 3, 1), null, 14, fall,
        posten.Length > 0 ? posten : [new("Beratung\nWorkshop mit \"Umlauten\" äöüß € und <Sonderzeichen>", 7.5m, Einheit.Stunde, 95m, 19, t.Kategorie("Dienstleistungen")), new("Fachbuch", 3, Einheit.Stueck, 19.99m, 7, t.Kategorie("Warenverkauf"), 10)],
        kunde, "Vielen Dank für deinen Auftrag.", "Ich freue mich auf die weitere Zusammenarbeit.", Steuerhinweis: fall == Steuerfall.Steuerfrei ? "Steuerfrei nach § 4 Nr. 21 UStG" : "");

    [Fact]
    public void SteuerJeSatzAusDerSumme()
    {
        // Drei Posten zu 0,33 €: je Zeile gerundet wären es 0,18 €, aus der Summe 0,19 €.
        var r = new Rechnung(0, Tag, Tag, null, 14, Steuerfall.Steuerpflichtig, [.. Enumerable.Repeat(new Rechnungsposten("x", 1, Einheit.Stueck, 0.33m, 19, 1), 3)]);
        Assert.Equal((99, 19, 118), (r.Netto.Cent, r.Steuer.Cent, r.Brutto.Cent));
    }

    [Fact]
    public void TeilzahlungenErgebenGenauDieRechnung()
    {
        var zufall = new Random(1);
        for (var lauf = 0; lauf < 500; lauf++)
        {
            var r = new Rechnung(0, Tag, Tag, null, 14, Steuerfall.Steuerpflichtig, [.. Enumerable.Range(0, zufall.Next(1, 6)).Select(_ => new Rechnungsposten("x", zufall.Next(1, 50) / 4m, Einheit.Stueck, zufall.Next(1, 99999) / 100m, zufall.Next(3) switch { 0 => 19, 1 => 7, _ => 0 }, zufall.Next(1, 4)))]);
            Assert.Equal(r.Brutto.Cent, r.Anteile.Sum(a => a.Brutto.Cent));
            Assert.Equal(r.Steuer.Cent, r.Anteile.Sum(a => a.Steuer.Cent));
            var gezahlt = new List<Rechnungsanteil>();
            var rest = r.Brutto.Cent;
            while (rest > 0)
            {
                var zahlung = gezahlt.Count > 20 ? rest : zufall.NextInt64(1, rest + 1);
                var teile = r.Aufteilen(new(zahlung), gezahlt);
                Assert.Equal(zahlung, teile.Sum(a => a.Brutto.Cent));
                gezahlt.AddRange(teile);
                rest -= zahlung;
            }
            foreach (var a in r.Anteile)
                Assert.Equal((a.Brutto.Cent, a.Steuer.Cent), (gezahlt.Where(g => (g.KategorieId, g.Satz) == (a.KategorieId, a.Satz)).Sum(g => g.Brutto.Cent), gezahlt.Where(g => (g.KategorieId, g.Satz) == (a.KategorieId, a.Satz)).Sum(g => g.Steuer.Cent)));
        }
    }

    [Fact]
    public void VomEntwurfBisZurBezahltenRechnung()
    {
        using var t = new Testbuch();
        var v = Neu(t);
        var kunde = Einrichten(t);
        var id = v.Speichern(Entwurf(t, kunde));
        Assert.Equal(Rechnungsstatus.Entwurf, v.Lesen(id).Status(Tag));
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(v.Vorschau(v.Lesen(id).Rechnung)[..4]));
        Assert.Empty(t.Belege.Suchen());
        v.Festschreiben(id);

        var stand = v.Lesen(id);
        // 7,5 × 95 = 712,50 zu 19 %: 135,38. 3 × 19,99 − 10 % = 53,97 zu 7 %: 3,78.
        Assert.Equal(("2026-0001", 90563L, Rechnungsstatus.Offen), (stand.Rechnung.Nummer, stand.Offen.Cent, stand.Status(Tag)));
        Assert.Equal(Rechnungsstatus.Ueberfaellig, stand.Status(Tag.AddDays(15)));
        var beleg = Assert.Single(t.Belege.Suchen());
        Assert.Empty(t.Belege.Suchen(nurOhneBuchung: true));
        Assert.Equal(t.Belege.Inhalt(beleg), v.Dokument(id));
        Assert.Contains("eigenen Schreibens", Assert.Throws<FachlicherFehler>(() => t.Belege.Loeschen(beleg.Id)).Message);

        // Spätere Änderungen am Kunden wirken nicht auf die Rechnung, und der Trigger schützt auch vor direktem Schreiben.
        t.Stammdaten.Speichern(t.Stammdaten.Kontakte().Single() with { Name = "Umbenannt" });
        Assert.Equal("Kunde GmbH", v.Lesen(id).Kunde);
        Assert.Throws<FachlicherFehler>(() => v.Speichern(v.Lesen(id).Rechnung));
        Assert.Throws<FachlicherFehler>(() => v.Loeschen(id));
        Assert.Throws<FachlicherFehler>(() => t.Datenbank.Schreiben(a => { a.Ausfuehren("UPDATE rechnung SET inhalt='{}'"); }));

        v.Zahlung(id, Tag.AddDays(3), new(40000), t.Bank);
        Assert.Equal(Rechnungsstatus.Teilbezahlt, v.Lesen(id).Status(Tag));
        Assert.Contains("höher", Assert.Throws<FachlicherFehler>(() => v.Zahlung(id, Tag, new(60000), t.Bank)).Message);
        v.Zahlung(id, Tag.AddDays(9), new(50563), t.Bank);
        Assert.Equal((Rechnungsstatus.Bezahlt, 0L), (v.Lesen(id).Status(Tag.AddDays(99)), v.Lesen(id).Offen.Cent));
        Assert.Equal(190563, t.Saldo());
        Assert.Equal(13538 + 378, v.Zahlungen(id).Sum(b => b.Positionen.Sum(p => p.Steuer.Cent)));
        Assert.Equal(2, t.Belege.Suchen().Single().Buchungen.Count);

        // Eine Zahlung lässt sich nach dem Festschreiben stornieren, die Rechnung ist dann wieder offen.
        t.Buchungen.Festschreiben(new(2026, 12, 31));
        t.Buchungen.Stornieren(v.Zahlungen(id)[1].Id);
        Assert.Equal(50563, v.Lesen(id).Offen.Cent);
        v.Ausbuchen(id, Tag.AddDays(40));
        Assert.Equal((Rechnungsstatus.Ausgebucht, 0L), (v.Lesen(id).Status(Tag.AddDays(99)), v.Lesen(id).Offen.Cent));
    }

    [Fact]
    public void StornoBekommtEigeneNummerUndErlaubtRueckzahlung()
    {
        using var t = new Testbuch();
        var v = Neu(t);
        var id = v.Speichern(Entwurf(t, Einrichten(t)));
        v.Festschreiben(id);
        v.Zahlung(id, Tag, new(90563), t.Bank);
        var storno = v.Stornieren(id, Tag.AddDays(1));
        Assert.Equal(("2026-0002", "2026-0001", -90563L), (v.Lesen(storno).Rechnung.Nummer, v.Lesen(storno).Rechnung.StornoNummer, v.Lesen(storno).Rechnung.Brutto.Cent));
        Assert.Equal((Rechnungsstatus.Storniert, -90563L), (v.Lesen(id).Status(Tag), v.Lesen(id).Offen.Cent));
        v.Zahlung(id, Tag.AddDays(2), new(-90563), t.Bank);
        Assert.Equal((0L, 100_000L), (v.Lesen(id).Offen.Cent, t.Saldo()));
        Assert.Throws<FachlicherFehler>(() => v.Stornieren(id, Tag.AddDays(3)));
        Assert.Throws<FachlicherFehler>(() => v.Stornieren(storno, Tag.AddDays(3)));
    }

    [Fact]
    public void JedesGeraetHatSeinenNummernkreis()
    {
        using var t = new Testbuch();
        var kunde = Einrichten(t);
        var (g1, g2) = (new Geraet(), new Geraet());
        var (erstes, zweites) = (Neu(t, g1), Neu(t, g2));
        erstes.GeraetAnmelden();
        zweites.GeraetAnmelden();
        string schreiben(Rechnungsverwaltung v, DateOnly tag)
        {
            var id = v.Speichern(Entwurf(t, kunde) with { Datum = tag });
            v.Festschreiben(id);
            return v.Lesen(id).Rechnung.Nummer!;
        }
        Assert.Equal("2026-0001", schreiben(erstes, Tag));
        Assert.Matches("^2026-[A-Z]{3}-0001$", schreiben(zweites, Tag));
        Assert.Equal("2026-0002", schreiben(erstes, Tag));
        Assert.Equal("2027-0001", schreiben(erstes, new(2027, 1, 2)));

        // Eine alte Sicherung setzt den Zähler im Buch zurück, das Gerät erinnert sich trotzdem.
        t.Datenbank.Schreiben(a => { a.Ausfuehren("UPDATE nummernstand SET letzte=0"); });
        Assert.Equal("2026-0003", schreiben(erstes, Tag));

        erstes.Speichern(new Rechnungseinstellungen(Praefix: "RE-"));
        erstes.LetzteNummerSetzen(2026, 99);
        Assert.Throws<FachlicherFehler>(() => erstes.LetzteNummerSetzen(2026, 50));
        Assert.Equal("RE-2026-0100", schreiben(erstes, Tag));
    }

    [Fact]
    public void FehlerVergibtKeineNummerUndHinterlaesstNichts()
    {
        using var t = new Testbuch();
        var kunde = Einrichten(t, Besteuerung.Kleinunternehmer);
        var geraet = new Geraet();
        var v = Neu(t, geraet);
        var falsch = v.Speichern(Entwurf(t, kunde));
        Assert.Contains("Kleinunternehmer", Assert.Throws<FachlicherFehler>(() => v.Festschreiben(falsch)).Message);
        var leer = v.Speichern(Entwurf(t, kunde, Steuerfall.Kleinunternehmer) with { KundeId = null, Posten = [] });
        var text = Assert.Throws<FachlicherFehler>(() => v.Festschreiben(leer)).Message;
        Assert.Contains("Kunden", text);
        Assert.Contains("Posten", text);
        Assert.Empty(t.Speicher.Dateien);
        Assert.Equal(0, v.LetzteNummer(2026));
    }

    [Fact]
    public void EigeneRechnungenLassenSichWiederLesen()
    {
        using var t = new Testbuch();
        var v = Neu(t);
        var id = v.Speichern(Entwurf(t, Einrichten(t)));
        v.Festschreiben(id);
        var leser = new ERechnungsleser();
        foreach (var datei in new[] { v.Dokument(id), v.XRechnung(id) })
        {
            var e = Assert.IsType<ERechnung>(leser.Lesen(datei));
            Assert.Empty(e.Pruefen());
            Assert.Equal(("2026-0001", 905.63m, "Muster & Söhne <Test>", "DE89370400440532013000", new DateOnly(2026, 3, 24)), (e.Nummer, e.Zahlbetrag, e.Verkaeufer.Name, e.Iban, e.Faellig!.Value));
            Assert.Equal(["Beratung\nWorkshop mit \"Umlauten\" äöüß € und <Sonderzeichen>", "Fachbuch"], e.Posten.Select(p => p.Text));
        }
        Assert.Null(leser.Lesen("%PDF-1.7 kaputt"u8.ToArray()));
        Assert.Null(leser.Lesen("<?xml version=\"1.0\"?><a/>"u8.ToArray()));
        Assert.Null(leser.Lesen("<?xml version=\"1.0\"?><!DOCTYPE a [<!ENTITY x SYSTEM \"file:///etc/passwd\">]><a>&x;</a>"u8.ToArray()));
    }

    [Fact]
    public void LangeRechnungBrichtAufMehrereSeitenUm()
    {
        using var t = new Testbuch();
        var v = Neu(t);
        var k = t.Kategorie("Dienstleistungen");
        var posten = Enumerable.Range(1, 60).Select(i => new Rechnungsposten($"Posten {i} mit einem recht langen Text, der in der Spalte ganz sicher umgebrochen werden muss\nZweite Zeile", i, Einheit.Stunde, 10, 19, k)).ToArray();
        var id = v.Speichern(Entwurf(t, Einrichten(t), Steuerfall.Steuerpflichtig, posten));
        v.Festschreiben(id);
        Ablegen("lang.pdf", v.Dokument(id));
        Assert.Empty(new ERechnungsleser().Lesen(v.Dokument(id))!.Pruefen());
    }

    /// <summary>Prüft alle Steuerfälle mit dem amtlichen Validator. Ohne KOSIT_VALIDATOR (Ordner mit jar und Konfiguration) wird übersprungen, in der CI ist er gesetzt.</summary>
    [Fact]
    public async Task KositValidatorNimmtAlleSteuerfaelleAn()
    {
        var ordner = Environment.GetEnvironmentVariable("KOSIT_VALIDATOR");
        Assert.SkipWhen(string.IsNullOrEmpty(ordner), "KOSIT_VALIDATOR ist nicht gesetzt.");
        var ziel = Directory.CreateTempSubdirectory("kosit").FullName;
        var dateien = new List<string>();
        foreach (var fall in Enum.GetValues<Steuerfall>().Where(f => f.ErlaubtBeiEinnahme()))
        {
            using var t = new Testbuch();
            var klein = fall == Steuerfall.Kleinunternehmer;
            var eu = fall is Steuerfall.LieferungEu or Steuerfall.LeistungEu;
            var kunde = Einrichten(t, klein ? Besteuerung.Kleinunternehmer : Besteuerung.Regelbesteuerung, eu ? "AT" : fall == Steuerfall.Ausfuhr ? "CH" : "DE", eu ? "ATU12345675" : fall == Steuerfall.EmpfaengerSchuldet ? "DE123456788" : "");
            if (klein || fall == Steuerfall.Steuerfrei) t.Stammdaten.Speichern(t.Stammdaten.Unternehmen() with { UstId = "" });
            var v = Neu(t);
            var id = v.Speichern(Entwurf(t, kunde, fall) with { LeistungBis = fall == Steuerfall.LeistungEu ? new DateOnly(2026, 3, 9) : null });
            v.Festschreiben(id);
            void ablegen(string name, byte[] xml) { dateien.Add(Path.Combine(ziel, name)); File.WriteAllBytes(dateien[^1], xml); }
            ablegen($"{fall}-x.xml", v.XRechnung(id));
            ablegen($"{fall}-z.xml", ERechnungsleser.AusPdf(v.Dokument(id)).Single());
            Ablegen($"{fall}.pdf", v.Dokument(id));
            var storno = v.Stornieren(id, Tag);
            ablegen($"{fall}-storno.xml", v.XRechnung(storno));
            if (fall == Steuerfall.Steuerpflichtig) Ablegen("Storno.pdf", v.Dokument(storno));
        }
        using var p = Process.Start(new ProcessStartInfo("java", ["-jar", Directory.GetFiles(ordner, "validator-*standalone.jar").Single(), "-r", Path.Combine(ordner, "konf"), "-s", Path.Combine(ordner, "konf", "scenarios.xml"), "-o", ziel, .. dateien]) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var (aus, fehler) = (p.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken), p.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken));
        await p.WaitForExitAsync(TestContext.Current.CancellationToken);
        var meldungen = dateien.Select(d => Path.Combine(ziel, Path.GetFileNameWithoutExtension(d) + "-report.xml")).SelectMany(b =>
        {
            if (!File.Exists(b)) return [$"{Path.GetFileName(b)} fehlt"];
            var x = System.Xml.Linq.XDocument.Load(b);
            var treffer = x.Descendants().Where(e => e.Name.LocalName == "message" && e.Attribute("level")?.Value is "error" or "warning").Select(e => $"{Path.GetFileName(b)}: {e.Attribute("code")?.Value} {e.Value}").ToList();
            if (!x.Descendants().Any(e => e.Name.LocalName == "accept")) treffer.Add($"{Path.GetFileName(b)} wurde nicht angenommen");
            return treffer;
        }).ToList();
        Assert.True(p.ExitCode == 0 && meldungen.Count == 0, string.Join("\n", meldungen.Distinct()) + "\n" + (meldungen.Count == 0 ? await aus + await fehler : ""));
        Directory.Delete(ziel, true);
    }

    /// <summary>Legt Dokumente zum Ansehen und für die Prüfung mit veraPDF ab, wenn RECHNUNGEN_ZIEL gesetzt ist.</summary>
    private static void Ablegen(string name, byte[] inhalt)
    {
        if (Environment.GetEnvironmentVariable("RECHNUNGEN_ZIEL") is { Length: > 0 } ziel) File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(ziel).FullName, name), inhalt);
    }

    [Fact]
    public void VomAngebotZurRechnung()
    {
        using var t = new Testbuch();
        var geraet = new Geraet();
        var v = Neu(t, geraet);
        var angebote = new Angebotsverwaltung(t.Datenbank, t.Stammdaten, t.Speicher, geraet, TimeProvider.System);
        var kunde = Einrichten(t);
        Assert.Throws<FachlicherFehler>(() => angebote.Speichern(Entwurf(t, kunde)));
        var id = angebote.Speichern(Entwurf(t, kunde) with { GueltigBis = Tag.AddDays(30) });
        Assert.Throws<FachlicherFehler>(() => angebote.InRechnung(id, Tag));
        angebote.Ausstellen(id);
        var stand = angebote.Lesen(id);
        Assert.Equal(("AN-2026-0001", Angebotsstatus.Offen, Angebotsstatus.Abgelaufen), (stand.Angebot.Nummer, stand.Status(Tag), stand.Status(Tag.AddDays(31))));
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(angebote.Dokument(id)[..4]));
        if (Environment.GetEnvironmentVariable("OWNLEDGER_PDFS") is { } ordner) File.WriteAllBytes(Path.Combine(ordner, "angebot.pdf"), angebote.Dokument(id));
        Assert.Throws<FachlicherFehler>(() => angebote.Loeschen(id));
        Assert.Throws<FachlicherFehler>(() => angebote.Speichern(stand.Angebot));
        Assert.Throws<FachlicherFehler>(() => t.Belege.Loeschen(t.Belege.Suchen().Single().Id));
        // Ein Angebot ist kein offener Betrag und verbraucht keine Rechnungsnummer.
        Assert.Empty(v.Alle());

        angebote.Beantworten(id, Angebotsstatus.Abgelehnt);
        angebote.Beantworten(id, null);
        var rechnung = angebote.InRechnung(id, Tag.AddDays(5));
        Assert.Equal((Angebotsstatus.Angenommen, rechnung), (angebote.Lesen(id).Status(Tag.AddDays(99)), angebote.Lesen(id).RechnungId!.Value));
        Assert.Throws<FachlicherFehler>(() => angebote.InRechnung(id, Tag));
        v.Festschreiben(rechnung);
        var r = v.Lesen(rechnung).Rechnung;
        Assert.Equal(("2026-0001", stand.Angebot.Brutto, Tag.AddDays(5), false), (r.Nummer, r.Brutto, r.Datum, r.IstAngebot));
        Assert.Contains("AN-2026-0001", r.Einleitung);

        angebote.Ausstellen(angebote.Speichern(stand.Angebot with { Id = 0 }));
        Assert.Equal("AN-2026-0002", angebote.Alle()[0].Angebot.Nummer);
        // Wird der Rechnungsentwurf wieder gelöscht, lässt sich das Angebot erneut übernehmen.
        var zweite = angebote.InRechnung(angebote.Alle()[0].Angebot.Id, Tag);
        v.Loeschen(zweite);
        angebote.InRechnung(angebote.Alle()[0].Angebot.Id, Tag);
    }

    [Fact]
    public void MahnenInStufen()
    {
        using var t = new Testbuch();
        var v = Neu(t);
        var mahnungen = new Mahnwesen(t.Datenbank, t.Stammdaten, t.Speicher, TimeProvider.System);
        var id = v.Speichern(Entwurf(t, Einrichten(t)));
        v.Festschreiben(id);
        Assert.Contains("überfällig", Assert.Throws<FachlicherFehler>(() => mahnungen.Erstellen(mahnungen.Vorlage(id, Tag.AddDays(14)))).Message);
        var erste = mahnungen.Vorlage(id, Tag.AddDays(20));
        Assert.Throws<FachlicherFehler>(() => mahnungen.Erstellen(erste with { Gebuehr = new(500) }));
        Assert.Empty(mahnungen.Zu(id));
        Assert.Single(t.Belege.Suchen());
        mahnungen.Erstellen(erste);
        v.Zahlung(id, Tag.AddDays(25), new(563), t.Bank);
        Assert.Contains("geändert", Assert.Throws<FachlicherFehler>(() => mahnungen.Erstellen(erste)).Message);
        var zweite = mahnungen.Vorlage(id, Tag.AddDays(30)) with { Gebuehr = new(500), Zinsen = new(123) };
        Assert.Equal((2, 90000L, 90623L), (zweite.Stufe, zweite.Offen.Cent, zweite.Summe.Cent));
        var nr = mahnungen.Erstellen(zweite);
        Assert.Equal(zweite with { Id = nr }, mahnungen.Zu(id)[1]);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(mahnungen.Dokument(nr)[..4]));
        if (Environment.GetEnvironmentVariable("OWNLEDGER_PDFS") is { } ordner) File.WriteAllBytes(Path.Combine(ordner, "mahnung.pdf"), mahnungen.Dokument(nr));
        Assert.Equal((3, 3), (mahnungen.Vorlage(id, Tag.AddDays(40)).Stufe, t.Belege.Suchen().Count));
        v.Stornieren(id, Tag.AddDays(50));
        Assert.Throws<FachlicherFehler>(() => mahnungen.Erstellen(zweite));
    }
}
