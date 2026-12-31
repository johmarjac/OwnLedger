using System.IO.Compression;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using OwnLedger.Application.Auswertungen;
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
