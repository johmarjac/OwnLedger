using System.IO.Compression;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using OwnLedger.Application.Auswertungen;
using OwnLedger.Application.Bank;
using OwnLedger.Application.Buchen;
using OwnLedger.Application.Rechnungen;
using OwnLedger.Application.Stammdaten;
using OwnLedger.Domain.Buchen;
using OwnLedger.Domain.Rechnungen;
using OwnLedger.Domain.Stammdaten;
using OwnLedger.Domain.Steuern;
using OwnLedger.Presentation.Anlagen;
using OwnLedger.Presentation.Bank;
using OwnLedger.Presentation.Buchen;
using OwnLedger.Presentation.Einstellungen;
using OwnLedger.Presentation.Grundlage;
using OwnLedger.Presentation.Navigation;
using OwnLedger.Presentation.Rechnungen;
using OwnLedger.Presentation.Sperre;
using OwnLedger.Presentation.Steuern;
using OwnLedger.Presentation.Uebersicht;
using Design = OwnLedger.Presentation.Einstellungen.Design;

namespace OwnLedger.Presentation.Tests;

public partial class OberflaecheTests
{
    private static byte[] Auszug(DateOnly heute) => Encoding.UTF8.GetBytes(
        $"Buchungstag;Empfänger;Verwendungszweck;Betrag\n{heute:dd.MM.yyyy};Kunde GmbH;Rechnung {heute.Year}-0001;119,00\n{heute:dd.MM.yyyy};Hosting AG;Server;-23,80\n{heute:dd.MM.yyyy};Ich;Übertrag;-500,00\n");

    private static long NeueRechnung(ServiceProvider dienste, decimal preis, DateOnly? tag = null)
    {
        var (r, d) = (dienste.GetRequiredService<IRechnungen>(), dienste.GetRequiredService<Rechnungsdienste>());
        var leer = d.Leer();
        var id = r.Speichern(leer with { Datum = tag ?? leer.Datum, LeistungVon = tag ?? leer.LeistungVon, KundeId = 1, Posten = [leer.Posten[0] with { Text = "Beratung", Einzelpreis = preis }] });
        r.Festschreiben(id);
        return id;
    }

    [AvaloniaFact]
    public async Task UebergebeneDateiOeffnetSichSofortOderNachDemEntsperren()
    {
        using var dienste = await MitKunde(new TestFenster());
        var (wurzel, haupt, sperre) = (dienste.GetRequiredService<WurzelModell>(), dienste.GetRequiredService<HauptModell>(), dienste.GetRequiredService<SperrModell>());
        var datei = new GewaehlteDatei("Kontoauszug", Auszug(dienste.GetRequiredService<Buchungsdienste>().Heute));
        await wurzel.DateiEmpfangen(datei);
        Assert.IsType<CsvEinlesen>(haupt.Inhalt);

        await wurzel.Sperren();
        await wurzel.DateiEmpfangen(datei);
        Assert.Same(sperre, wurzel.Inhalt);
        Assert.Contains("entsperrt", sperre.Hinweis);
        sperre.Passwort = Passwort;
        await sperre.EntsperrenCommand.ExecuteAsync(null);
        Assert.IsType<CsvEinlesen>(haupt.Inhalt);
        Assert.Null(sperre.Hinweis);

        // Beim nächsten Entsperren kommt sie nicht noch einmal.
        await wurzel.Sperren();
        sperre.Passwort = Passwort;
        await sperre.EntsperrenCommand.ExecuteAsync(null);
        Assert.IsNotType<CsvEinlesen>(haupt.Inhalt);
    }

    [AvaloniaFact]
    public async Task UebergebenesPdfWirdKontoauszugOderBeleg()
    {
        static byte[] Pdf(params string[] zeilen)
        {
            using var b = new UglyToad.PdfPig.Writer.PdfDocumentBuilder();
            var schrift = b.AddStandard14Font(UglyToad.PdfPig.Fonts.Standard14Fonts.Standard14Font.Helvetica);
            var seite = b.AddPage(UglyToad.PdfPig.Content.PageSize.A4);
            for (var i = 0; i < zeilen.Length; i++) seite.AddText(zeilen[i], 10, new(40, 700 - 30 * i), schrift);
            return b.Build();
        }
        using var dienste = await MitKunde(new TestFenster());
        var (wurzel, haupt, belege) = (dienste.GetRequiredService<WurzelModell>(), dienste.GetRequiredService<HauptModell>(), dienste.GetRequiredService<IBelege>());

        // Ohne Umsätze bleibt nur der Beleg.
        await wurzel.DateiEmpfangen(new("Brief.pdf", Pdf("Vielen Dank")));
        Assert.IsType<BelegAnsehen>(haupt.Inhalt);
        Assert.Equal("Brief.pdf", belege.Suchen().Single().Name);

        var auszug = new GewaehlteDatei("Auszug.pdf", Pdf("01.03.2026 Hosting -10,00", "02.03.2026 Kunde 50,00"));
        var wahl = wurzel.DateiEmpfangen(auszug);
        await Warten(() => wurzel.Dialog.Offen);
        wurzel.Dialog.Antworten[0].Befehl.Execute(null);
        await wahl;
        Assert.Contains("2 Umsätze", Assert.IsType<CsvEinlesen>(haupt.Inhalt).Zusammenfassung);
        Assert.Single(belege.Suchen());

        wahl = wurzel.DateiEmpfangen(auszug);
        await Warten(() => wurzel.Dialog.Offen);
        wurzel.Dialog.Antworten[1].Befehl.Execute(null);
        await wahl;
        Assert.IsType<BelegAnsehen>(haupt.Inhalt);
        Assert.Equal(2, belege.Suchen().Count);
    }

    [Theory]
    [InlineData("Hosting", "Hosting", "Hosting", "")]
    [InlineData("Gebühr", "Hosting", "Gebühr", "Hosting")]
    [InlineData("", "Server", "Server", "")]
    [InlineData("", "", "Ohne Angabe", "")]
    public void UmsatzzeileNenntNichtsDoppelt(string partner, string zweck, string oben, string darunter)
    {
        var zeile = new Umsatzzeile(new Bankumsatz(1, 1, new(new(2026, 12, 15), new(-1010), partner, "", zweck), null), "Bank");
        Assert.Equal((oben, darunter), (zeile.Partner, zeile.Zweck));
    }

    [AvaloniaFact]
    public async Task KontoumsaetzeEinlesenUndZuordnen()
    {
        var auswahl = new TestFenster();
        using var dienste = await MitKunde(auswahl);
        var heute = dienste.GetRequiredService<Buchungsdienste>().Heute;
        dienste.GetRequiredService<IStammdaten>().Speichern(new Geldkonto(0, "Kasse", Geldkontoart.Kasse, "", default, new(2020, 1, 1)));
        var rechnung = NeueRechnung(dienste, 100);
        auswahl.Dateien.Add(new("umsatz.csv", Auszug(heute)));
        var seite = Seite<BankSeite>(dienste);
        Assert.True(seite.Umsaetze!.Leer);
        await seite.EinlesenCommand.ExecuteAsync(null);
        var csv = Assert.IsType<CsvEinlesen>(seite.Unterseite);
        Assert.StartsWith("3 Umsätze", csv.Zusammenfassung);
        var tag = csv.Tag;
        csv.Tag = csv.Spalten[2];
        Assert.False(csv.Lesbar);
        csv.Tag = tag;
        await csv.EinlesenCommand.ExecuteAsync(null);
        Assert.Null(seite.Unterseite);

        var zeilen = seite.Umsaetze.Zeilen;
        Assert.Equal([true, false, false], zeilen.Select(z => z.HatVorschlag));
        await seite.Umsaetze.UebernehmenCommand.ExecuteAsync(zeilen[0]);
        Assert.Equal(0, dienste.GetRequiredService<IRechnungen>().Lesen(rechnung).Offen.Cent);

        // Als Ausgabe erfassen: Betrag, Tag und Name sind schon da.
        await MitAntwort(dienste, seite.Umsaetze.BuchungCommand.ExecuteAsync(zeilen[1]));
        var form = Assert.IsType<BuchungBearbeiten>(seite.Unterseite);
        Assert.Equal(("Hosting AG", "23,80", "Server"), (form.Kontakt, form.Positionen[0].Betrag, form.Text));
        form.Positionen[0].Kategorie = form.Kategorien.Single(k => k.Name == "Software und EDV");
        await form.SpeichernCommand.ExecuteAsync(null);
        Assert.Null(seite.Unterseite);

        var letzter = Assert.Single(seite.Umsaetze.Zeilen);
        await MitAntwort(dienste, seite.Umsaetze.BuchungCommand.ExecuteAsync(letzter), 3);
        await Assert.IsType<BuchungBearbeiten>(seite.Unterseite).SpeichernCommand.ExecuteAsync(null);
        Assert.True(seite.Umsaetze.Leer);
        var staende = dienste.GetRequiredService<IStammdaten>().Kontostaende();
        Assert.Equal(250_000 + 11_900 - 2_380 - 50_000, staende[0].Saldo.Cent);
        Assert.Equal(50_000, staende.Single(k => k.Konto.Name == "Kasse").Saldo.Cent);
    }

    [AvaloniaFact]
    public async Task SteuernZeigenWerteUndIhreHerkunft()
    {
        var auswahl = new TestFenster();
        using var dienste = await MitKunde(auswahl);
        var d = dienste.GetRequiredService<Buchungsdienste>();
        var monat = new DateOnly(d.Heute.Year, d.Heute.Month, 1);
        var kategorie = d.Stammdaten.Kategorien().Single(k => k.Name == "Dienstleistungen").Id;
        d.Buchungen.Speichern(new Buchung(0, Buchungsart.Einnahme, monat, "Website", [new(kategorie, null, new(119_000), Steuerfall.Steuerpflichtig, 19, new(19_000))], 1));
        var seite = Seite<SteuernSeite>(dienste);
        Assert.Equal(("Gewinn", "1.190,00 €"), (seite.Ergebnisname, seite.Ergebnis));
        Assert.Equal(["1.000,00 €", "190,00 €"], seite.Gruppen.Single().Zeilen.Select(z => z.Betrag));
        seite.OeffnenCommand.Execute(seite.Gruppen[0].Zeilen[0]);
        var herkunft = Assert.IsType<Herkunft>(seite.Unterseite);
        herkunft.Gewaehlt = herkunft.Zeilen.Single();
        Assert.IsType<BuchungBearbeiten>(seite.Unterseite);
        await dienste.GetRequiredService<HauptModell>().Zurueck();
        Assert.Same(herkunft, seite.Unterseite);
        await dienste.GetRequiredService<HauptModell>().Zurueck();

        seite.Ansicht = seite.Ansichten[1];
        seite.Zeitraum = seite.Zeitraeume.Single(z => z.Wert.Von <= d.Heute && z.Wert.Bis >= d.Heute && z.Wert.Art != Voranmeldung.Keine);
        Assert.Equal(("Zu zahlen", "190,00 €"), (seite.Ergebnisname, seite.Ergebnis));
        if (d.Heute.Year is 2026 or 2027) Assert.Equal("Kennzahl 81, Zeile 13", seite.Gruppen[0].Zeilen[0].Formular);
        var frist = seite.Ergebniszusatz;
        seite.Dauerfrist = true;
        Assert.NotEqual(frist, seite.Ergebniszusatz);
        await seite.CsvSpeichernCommand.ExecuteAsync(null);
        Assert.Contains("Zahllast;;190,00", Encoding.UTF8.GetString(auswahl.Gespeichert!.ToArray()));
        // Die Auswahl bleibt beim erneuten Laden.
        var zeitraum = seite.Zeitraum;
        seite.Laden();
        Assert.Equal(zeitraum, seite.Zeitraum);
    }

    [AvaloniaFact]
    public async Task UebersichtKachelnUndVollexport()
    {
        var auswahl = new TestFenster();
        using var dienste = await MitKunde(auswahl);
        var seite = Seite<UebersichtSeite>(dienste);
        Assert.Equal(["konten", "jahr", "rechnungen", "umsatzsteuer"], seite.Kacheln.Select(k => k.Id));
        seite.KachelnWaehlenCommand.Execute(null);
        var wahl = Assert.IsType<Kachelauswahl>(seite.Unterseite);
        wahl.Schalter[1].Sichtbar = false;
        await wahl.SpeichernCommand.ExecuteAsync(null);
        Assert.Equal(["konten", "rechnungen", "umsatzsteuer"], seite.Kacheln.Select(k => k.Id));

        await MitAntwort(dienste, Seite<EinstellungenSeite>(dienste).VollexportCommand.ExecuteAsync(null));
        using var zip = new ZipArchive(new MemoryStream(auswahl.Gespeichert!.ToArray()));
        Assert.NotNull(zip.GetEntry("daten/alles.json"));

        await Seite<EinstellungenSeite>(dienste).VerfahrensdokumentationCommand.ExecuteAsync(null);
        var vorlage = Encoding.UTF8.GetString(auswahl.Gespeichert!.ToArray());
        Assert.Contains("Testfirma", vorlage);
        Assert.DoesNotContain("{{", vorlage);

        await Seite<EinstellungenSeite>(dienste).LizenzenCommand.ExecuteAsync(null);
        var lizenzen = Encoding.UTF8.GetString(auswahl.Gespeichert!.ToArray());
        Assert.All(["NSec.Cryptography", "Apache License", "SIL OPEN FONT LICENSE", "GNU GENERAL PUBLIC LICENSE"], t => Assert.Contains(t, lizenzen));
    }

    [AvaloniaTheory]
    [InlineData(1100, 750, Design.Hell)]
    [InlineData(390, 800, Design.Hell)]
    [InlineData(390, 800, Design.Dunkel)]
    public async Task SteuerUndBankseitenLassenSichZeichnen(int breite, int hoehe, Design design)
    {
        var auswahl = new TestFenster();
        using var dienste = await MitKunde(auswahl);
        dienste.GetRequiredService<Designwahl>().Aktuell = design;
        var d = dienste.GetRequiredService<Buchungsdienste>();
        long kategorie(string name) => d.Stammdaten.Kategorien().Single(k => k.Name == name).Id;
        var tag = new DateOnly(d.Heute.Year, d.Heute.Month, 1);
        NeueRechnung(dienste, 100);
        d.Buchungen.Speichern(new Buchung(0, Buchungsart.Einnahme, tag, "Website", [new(kategorie("Dienstleistungen"), null, new(1_190_000), Steuerfall.Steuerpflichtig, 19, new(190_000))], 1));
        d.Buchungen.Speichern(new Buchung(0, Buchungsart.Ausgabe, tag, "Essen", [new(kategorie("Bewirtung von Geschäftspartnern"), null, new(11_900), Steuerfall.Steuerpflichtig, 19, new(1_900))], 1));
        d.Buchungen.Speichern(new Buchung(0, Buchungsart.Ausgabe, tag, "Cloud", [new(kategorie("Software und EDV"), null, new(5_000), Steuerfall.ReverseChargeEu, 19, new(950))], 1));
        auswahl.Dateien.Add(new("umsatz.csv", Auszug(d.Heute)));

        var fenster = Zeigen(dienste, breite, hoehe, out var ansicht);
        var nr = 40;
        void bild(string name)
        {
            Bild(fenster, $"{nr++}-{name}-{breite}-{design}");
            Assert.DoesNotContain(ansicht.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.Contains("OwnLedger.") == true);
        }
        void unten() => ansicht.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Extent.Height > s.Viewport.Height).ScrollToEnd();
        var steuern = Seite<SteuernSeite>(dienste);
        bild("eur");
        unten();
        bild("eur-unten");
        steuern.Ansicht = steuern.Ansichten[1];
        steuern.Zeitraum = steuern.Zeitraeume[^1];
        bild("ust");
        steuern.DatevCommand.Execute(null);
        bild("datev");
        steuern.OeffnenCommand.Execute(steuern.Gruppen[0].Zeilen[0]);
        bild("herkunft");
        d.Buchungen.Speichern(new Buchung(0, Buchungsart.Ausgabe, tag, "Kamera mit Objektiv", [new(kategorie("Anschaffung von Anlagegütern über 800 €"), null, new(428_400), Steuerfall.Steuerpflichtig, 19, new(68_400))], 1));
        var kamera = dienste.GetRequiredService<IAnlagen>();
        kamera.Speichern(new Anlage(0, "Laptop", Anlagenart.Beweglich, Abschreibungsart.Sofort, tag, new(150_000)));
        kamera.Speichern(new Anlage(0, "Schreibtisch", Anlagenart.Beweglich, Abschreibungsart.Degressiv, tag, new(200_000), 13, 23));
        var anlagen = Seite<AnlagenSeite>(dienste);
        bild("anlagen");
        anlagen.Gewaehlt = anlagen.Zeilen[1];
        bild("anlage");
        unten();
        bild("anlage-unten");
        var bank = Seite<BankSeite>(dienste);
        await bank.EinlesenCommand.ExecuteAsync(null);
        bild("csv");
        await ((CsvEinlesen)bank.Unterseite!).EinlesenCommand.ExecuteAsync(null);
        bild("bank");
        var uebersicht = Seite<UebersichtSeite>(dienste);
        bild("uebersicht");
        uebersicht.KachelnWaehlenCommand.Execute(null);
        bild("kacheln");
        fenster.Close();
    }

    [AvaloniaFact]
    public async Task DatevStapelBuchtAufDieKontenDesRahmens()
    {
        var auswahl = new TestFenster();
        using var dienste = await MitKunde(auswahl);
        var d = dienste.GetRequiredService<Buchungsdienste>();
        var tag = new DateOnly(d.Heute.Year, 1, 1);
        long kategorie(string name) => d.Stammdaten.Kategorien().Single(k => k.Name == name).Id;
        d.Buchungen.Speichern(new Buchung(0, Buchungsart.Einnahme, tag, "Website; „fertig“", [new(kategorie("Dienstleistungen"), null, new(119_000), Steuerfall.Steuerpflichtig, 19, new(19_000))], 1, KontaktId: 1, Belegnummer: "2026_0001/a"));
        d.Buchungen.Speichern(new Buchung(0, Buchungsart.Ausgabe, tag, "Essen", [new(kategorie("Bewirtung von Geschäftspartnern"), null, new(11_900), Steuerfall.Steuerpflichtig, 19, new(1_900))], 1));
        d.Buchungen.Speichern(new Buchung(0, Buchungsart.Ausgabe, tag, "Bußgeld", [new(kategorie("Bußgelder und nicht Abziehbares"), null, new(2_000), Steuerfall.Ohne, 0, default)], 1));

        var seite = Seite<SteuernSeite>(dienste);
        seite.DatevCommand.Execute(null);
        var export = Assert.IsType<DatevExportieren>(seite.Unterseite);
        Assert.False(export.Ungespeichert);
        // Für ein Konto ohne Vorgabe entsteht keine unvollständige Datei.
        await export.ExportierenCommand.ExecuteAsync(null);
        Assert.Null(auswahl.Gespeichert);
        Assert.Contains("Bußgelder", export.Hinweise[0]);

        export.Rahmen = export.AlleRahmen[1];
        (export.Berater, export.Mandant) = ("29098", "55003");
        export.Kategorien.Single(k => k.Name.StartsWith("Bußgelder")).Konto = "6645";
        Assert.True(export.Ungespeichert);
        await export.ExportierenCommand.ExecuteAsync(null);
        Assert.False(export.Ungespeichert);
        Assert.StartsWith("EXTF_", auswahl.Name);

        var zeilen = CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetString(auswahl.Gespeichert!.ToArray()).Split("\r\n");
        var kopf = zeilen[0].Split(';');
        Assert.Equal(31, kopf.Length);
        Assert.Equal(["\"EXTF\"", "700", "21", "\"Buchungsstapel\"", "13"], kopf[..5]);
        Assert.Equal(["29098", "55003", $"{d.Heute.Year}0101", "4", $"{d.Heute.Year}0101", $"{d.Heute.Year}1231"], kopf[10..16]);
        Assert.Equal("\"04\"", kopf[26]);
        Assert.Equal((125, "Festschreibung"), (zeilen[1].Split(';').Length, zeilen[1].Split(';')[113]));
        Assert.StartsWith("1190,00;\"S\";\"EUR\";;;;1800;4400;;0101;\"20260001/a\";", zeilen[2]);
        Assert.Contains("Website; „fertig“\"", zeilen[2]);
        Assert.StartsWith("35,70;\"H\";\"EUR\";;;;1800;6644;\"9\";0101;", zeilen[3]);
        Assert.StartsWith("83,30;\"H\";\"EUR\";;;;1800;6640;\"9\";0101;", zeilen[4]);
        Assert.StartsWith("20,00;\"H\";\"EUR\";;;;1800;6645;;0101;", zeilen[5]);
        Assert.Equal(["", 125], new object[] { zeilen[6], zeilen[4].Split(';').Length });
    }

    [AvaloniaFact]
    public async Task ZusammenfassendeMeldungFasstJeKundeZusammen()
    {
        var auswahl = new TestFenster();
        using var dienste = await MitKunde(auswahl);
        var d = dienste.GetRequiredService<Buchungsdienste>();
        var s = d.Stammdaten;
        s.Speichern(s.Unternehmen() with { UstId = "DE123456788" });
        var jahr = d.Heute.Year;
        var paris = s.Speichern(new Kontakt(0, "Paris SARL", true, false, "", "Rue 1", "75001", "Paris", "FR", "FR 12 345678901"));
        var (r, rd) = (dienste.GetRequiredService<IRechnungen>(), dienste.GetRequiredService<Rechnungsdienste>());
        long rechnung(int monat, decimal preis, Steuerfall fall)
        {
            var leer = rd.Leer();
            var id = r.Speichern(leer with { Datum = new(jahr, monat, 5), LeistungVon = new(jahr, monat, 5), Steuerfall = fall, KundeId = paris, Posten = [leer.Posten[0] with { Text = "x", Einzelpreis = preis }] });
            r.Festschreiben(id);
            return id;
        }
        rechnung(1, 100.40m, Steuerfall.LeistungEu);
        rechnung(2, 100.40m, Steuerfall.LeistungEu);
        rechnung(3, 60_000, Steuerfall.LieferungEu);
        // Storno im nächsten Vierteljahr wirkt erst dort. Eine Einnahme ohne Rechnung zählt auch.
        r.Stornieren(rechnung(3, 50, Steuerfall.LeistungEu), new(jahr, 4, 2));
        var ohne = s.Kategorien().First(k => k.Richtung == Buchungsrichtung.Einnahme).Id;
        d.Buchungen.Speichern(new Buchung(0, Buchungsart.Einnahme, new(jahr, 2, 1), "Ohne Kontakt", [new(ohne, null, new(1_000), Steuerfall.LeistungEu, 0, default)], 1));

        var seite = Seite<SteuernSeite>(dienste);
        seite.Ansicht = seite.Ansichten[2];
        seite.Zeitraum = seite.Zeitraeume.Single(z => z.Name == $"1. Quartal {jahr}");
        Assert.True(seite.MitZeitraum && !seite.IstUmsatzsteuer);
        Assert.Equal([("USt-IdNr. fehlt", "10 €"), ("FR12345678901", "251 €"), ("FR12345678901", "60.000 €")], seite.Gruppen.SelectMany(g => g.Zeilen).Select(z => (z.Name, z.Betrag)));
        Assert.Contains(seite.Hinweise, h => h.Contains("USt-IdNr."));
        Assert.Contains(seite.Hinweise, h => h.Contains("50.000"));
        await seite.CsvSpeichernCommand.ExecuteAsync(null);
        Assert.Contains("FR;12345678901;251;S;Paris SARL", Encoding.UTF8.GetString(auswahl.Gespeichert!.ToArray()));
        seite.Zeitraum = seite.Zeitraeume.Single(z => z.Wert == new Steuerzeitraum(jahr, Voranmeldung.Monatlich, 4));
        Assert.Equal(("-50 €", new DateOnly(2026, 5, 25)), (seite.Ergebnis.Replace("\u2212", "-"), ZusammenfassendeMeldung.Faellig(new(2026, Voranmeldung.Monatlich, 4))));
        Assert.Equal(new DateOnly(2026, 7, 27), ZusammenfassendeMeldung.Faellig(new(2026, Voranmeldung.Vierteljaehrlich, 2)));
    }

    [AvaloniaFact]
    public async Task AnlageVomKaufBisZurEur()
    {
        using var dienste = await MitKunde(new TestFenster());
        var d = dienste.GetRequiredService<Buchungsdienste>();
        var jahr = d.Heute.Year;
        var kauf = d.Stammdaten.Kategorien().Single(k => k.Posten == EurPosten.Anlagekauf).Id;
        d.Buchungen.Speichern(new Buchung(0, Buchungsart.Ausgabe, new(jahr, 1, 1), "Kamera", [new(kauf, null, new(428_400), Steuerfall.Steuerpflichtig, 19, new(68_400))], 1));
        Assert.Contains(Seite<UebersichtSeite>(dienste).Aufgaben, a => a.Titel == "Anschaffung abschreiben");
        var steuern = Seite<SteuernSeite>(dienste);
        // Der Kauf selbst ist keine Ausgabe, nur die gezahlte Vorsteuer.
        Assert.Equal("\u2212684,00 €".Replace("\u2212", ""), steuern.Ergebnis.Replace("\u2212", ""));
        Assert.Contains(steuern.Hinweise, h => h.Contains("noch nicht im Anlagenverzeichnis"));

        var seite = Seite<AnlagenSeite>(dienste);
        seite.ErfassenCommand.Execute(seite.Kaeufe.Single());
        var form = Assert.IsType<AnlageBearbeiten>(seite.Unterseite);
        Assert.Equal(("Kamera", "3600,00"), (form.Name, form.Kosten));
        form.Jahre = "3";
        Assert.Equal(["1.200,00 €", "1.200,00 €", "1.200,00 €"], form.Plan.Select(p => p.Abschreibung));
        await form.SpeichernCommand.ExecuteAsync(null);
        Assert.Empty(seite.Kaeufe);
        Assert.Equal("2.400,00 €", seite.Zeilen.Single().Buchwert);

        steuern.Laden();
        Assert.Contains(steuern.Gruppen.SelectMany(g => g.Zeilen), z => z is { Name: "Abschreibung beweglicher Wirtschaftsgüter", Betrag: "1.200,00 €" });
        Assert.DoesNotContain(steuern.Hinweise, h => h.Contains("Anlagenverzeichnis"));
        steuern.OeffnenCommand.Execute(steuern.Gruppen.SelectMany(g => g.Zeilen).Single(z => z.Name.StartsWith("Abschreibung")));
        var herkunft = (Herkunft)steuern.Unterseite!;
        herkunft.Gewaehlt = herkunft.Zeilen.Single();
        Assert.IsType<AnlageBearbeiten>(steuern.Unterseite);
    }
}
