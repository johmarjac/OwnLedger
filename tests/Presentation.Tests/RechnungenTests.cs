using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using OwnLedger.Application.Buchen;
using OwnLedger.Application.Rechnungen;
using OwnLedger.Application.Stammdaten;
using OwnLedger.Domain.Rechnungen;
using OwnLedger.Domain.Stammdaten;
using OwnLedger.Domain.Steuern;
using OwnLedger.Presentation.Buchen;
using OwnLedger.Presentation.Einstellungen;
using OwnLedger.Presentation.Grundlage;
using OwnLedger.Presentation.Navigation;
using OwnLedger.Presentation.Rechnungen;
using OwnLedger.Presentation.Stammdaten;
using OwnLedger.Presentation.Uebersicht;
using Design = OwnLedger.Presentation.Einstellungen.Design;

namespace OwnLedger.Presentation.Tests;

public partial class OberflaecheTests
{
    private static async Task<ServiceProvider> MitKunde(TestFenster? fenster = null)
    {
        var dienste = await Eingerichtet(Besteuerung.Regelbesteuerung, fenster);
        var s = dienste.GetRequiredService<IStammdaten>();
        s.Speichern(s.Unternehmen() with { Steuernummer = "12/345/67890", Iban = "DE89370400440532013000", Email = "erika@example.org", Telefon = "0123 456789" });
        s.Speichern(new Kontakt(0, "Kunde GmbH", true, false, "", "Nebenweg 2", "54321", "Kundenort", Email: "einkauf@example.com"));
        return dienste;
    }

    private static async Task MitAntwort(ServiceProvider dienste, Task lauf, int antwort = 0)
    {
        dienste.GetRequiredService<Dialogmodell>().Antworten[antwort].Befehl.Execute(null);
        await lauf;
    }

    [AvaloniaFact]
    public async Task RechnungSchreibenAusstellenUndBezahlen()
    {
        var auswahl = new TestFenster();
        using var dienste = await MitKunde(auswahl);
        var dialog = dienste.GetRequiredService<Dialogmodell>();
        var seite = Seite<RechnungenSeite>(dienste);
        seite.NeuCommand.Execute(null);
        var form = Assert.IsType<RechnungBearbeiten>(seite.Unterseite);
        Assert.False(form.Ungespeichert);

        // Kunde neu anlegen und mit den bisherigen Eingaben zurückkommen.
        form.Posten[0].Text = "Beratung";
        form.KundeBearbeitenCommand.Execute(null);
        var kontakt = Assert.IsType<KontaktBearbeiten>(seite.Unterseite);
        (kontakt.Name, kontakt.Strasse, kontakt.Plz, kontakt.Ort) = ("Neue AG", "Ring 1", "10115", "Berlin");
        await kontakt.SpeichernCommand.ExecuteAsync(null);
        Assert.Same(form, seite.Unterseite);
        Assert.Equal(("Neue AG", "Beratung"), (form.Kunde?.Name, form.Posten[0].Text));

        (form.Posten[0].Menge, form.Posten[0].Preis) = ("2,5", "80,1234");
        Assert.Equal("200,31 €", form.Posten[0].Summe);
        Assert.Contains("gesamt 238,37 €", form.Summe);
        form.PostenHinzufuegenCommand.Execute(null);
        form.Posten[1].Menge = "viel";
        await form.SpeichernCommand.ExecuteAsync(null);
        Assert.Contains("Menge", dialog.Meldung);
        form.PostenEntfernenCommand.Execute(form.Posten[1]);

        await MitAntwort(dienste, form.FestschreibenCommand.ExecuteAsync(null));
        var ansehen = Assert.IsType<RechnungAnsehen>(seite.Unterseite);
        Assert.Contains("0001", ansehen.Titel);
        Assert.Equal("Offen", ansehen.Status);
        await ansehen.PdfSpeichernCommand.ExecuteAsync(null);
        Assert.Equal(dienste.GetRequiredService<IRechnungen>().Dokument(1), auswahl.Gespeichert!.ToArray());
        await ansehen.XRechnungSpeichernCommand.ExecuteAsync(null);
        Assert.Contains("Käuferreferenz", dialog.Meldung);

        ansehen.ZahlungCommand.Execute(null);
        var zahlung = Assert.IsType<ZahlungErfassen>(seite.Unterseite);
        Assert.Equal("238,37", zahlung.Betrag);
        zahlung.Betrag = "100";
        await zahlung.SpeichernCommand.ExecuteAsync(null);
        Assert.Same(ansehen, seite.Unterseite);
        Assert.Equal("Teilbezahlt", ansehen.Status);
        await MitAntwort(dienste, ansehen.AusbuchenCommand.ExecuteAsync(null));
        Assert.Equal("Ausgebucht", ansehen.Status);

        await MitAntwort(dienste, ansehen.StornierenCommand.ExecuteAsync(null));
        Assert.StartsWith("Stornorechnung", Assert.IsType<RechnungAnsehen>(seite.Unterseite).Titel);
        await dienste.GetRequiredService<HauptModell>().Zurueck();
        Assert.Equal(["Stornorechnung", "Storniert"], seite.Zeilen.Select(z => z.Status));
    }

    [AvaloniaFact]
    public async Task AngebotWirdRechnungUndDieWirdGemahnt()
    {
        var auswahl = new TestFenster();
        using var dienste = await MitKunde(auswahl);
        var d = dienste.GetRequiredService<Rechnungsdienste>();
        var dialog = dienste.GetRequiredService<Dialogmodell>();
        var seite = Seite<RechnungenSeite>(dienste);
        seite.AngeboteCommand.Execute(null);
        var liste = Assert.IsType<Angebotsliste>(seite.Unterseite);
        liste.NeuCommand.Execute(null);
        var form = Assert.IsType<RechnungBearbeiten>(seite.Unterseite);
        Assert.Equal("Neues Angebot", form.Titel);
        form.Kunde = form.Kunden.Single();
        (form.Posten[0].Text, form.Posten[0].Preis) = ("Beratung", "100");
        await MitAntwort(dienste, form.FestschreibenCommand.ExecuteAsync(null));
        var angebot = Assert.IsType<AngebotAnsehen>(seite.Unterseite);
        await angebot.PdfSpeichernCommand.ExecuteAsync(null);
        Assert.Equal(d.Angebote.Dokument(1), auswahl.Gespeichert!.ToArray());
        await angebot.AblehnenCommand.ExecuteAsync(null);
        Assert.Equal(("Abgelehnt", true), (angebot.Status, angebot.IstAbgelehnt));
        await dienste.GetRequiredService<HauptModell>().Zurueck();
        Assert.Same(liste, seite.Unterseite);
        Assert.Equal("Abgelehnt", liste.Zeilen.Single().Status);
        await angebot.InRechnungCommand.ExecuteAsync(null);
        var rechnung = Assert.IsType<RechnungBearbeiten>(seite.Unterseite);
        Assert.Equal("Rechnungsentwurf", rechnung.Titel);

        // Fällig war sie vor zwei Wochen.
        rechnung.Datum = rechnung.LeistungVon = Anzeige.AlsZeit(d.Buchen.Heute.AddDays(-28));
        await MitAntwort(dienste, rechnung.FestschreibenCommand.ExecuteAsync(null));
        var ansehen = Assert.IsType<RechnungAnsehen>(seite.Unterseite);
        Assert.True(ansehen.KannMahnen);
        ansehen.MahnenCommand.Execute(null);
        var mahnung = Assert.IsType<MahnungSchreiben>(seite.Unterseite);
        Assert.Equal(("Zahlungserinnerung", false), (mahnung.Stufe.Name, mahnung.MitKosten));
        mahnung.Stufe = mahnung.Stufen[1];
        Assert.StartsWith("auf meine", mahnung.Text);
        (mahnung.Text, mahnung.Gebuehr) = ("Bitte zahlen.", "x");
        await mahnung.ErstellenCommand.ExecuteAsync(null);
        Assert.Contains("5,00", dialog.Meldung);
        mahnung.Gebuehr = "5";
        Assert.Equal("Zu zahlen 124,00 €", mahnung.Summe);
        mahnung.Stufe = mahnung.Stufen[2];
        Assert.Equal("Bitte zahlen.", mahnung.Text);
        await mahnung.ErstellenCommand.ExecuteAsync(null);
        Assert.Same(ansehen, seite.Unterseite);
        Assert.StartsWith("Letzte Mahnung", ansehen.Mahnungen.Single().Text);
        await ansehen.MahnungSpeichernCommand.ExecuteAsync(ansehen.Mahnungen[0]);
        Assert.Equal(d.Mahnungen.Dokument(1), auswahl.Gespeichert!.ToArray());
    }

    [AvaloniaFact]
    public async Task EmpfangeneERechnungWirdAlsAusgabeUebernommen()
    {
        var auswahl = new TestFenster();
        using var dienste = await MitKunde(auswahl);
        // Die eigene Rechnung dient hier als empfangene.
        var r = dienste.GetRequiredService<IRechnungen>();
        var d = dienste.GetRequiredService<Rechnungsdienste>();
        var leer = d.Leer();
        var id = r.Speichern(leer with { KundeId = 1, Posten = [leer.Posten[0] with { Text = "Papier", Einzelpreis = 100 }, leer.Posten[0] with { Text = "Buch", Einzelpreis = 10, Satz = 7 }] });
        r.Festschreiben(id);
        auswahl.Dateien.Add(new("eingang.pdf", [.. r.Dokument(id), (byte)'\n']));

        var seite = Seite<BelegeSeite>(dienste);
        await seite.AusDateiCommand.ExecuteAsync(null);
        seite.Gewaehlt = seite.Zeilen.Single(z => z.Name == "eingang.pdf");
        var beleg = Assert.IsType<BelegAnsehen>(seite.Unterseite);
        await beleg.Vorschau;
        Assert.True(beleg.KannERechnungBuchen);
        Assert.False(beleg.ERechnung!.HatFehler);
        await beleg.ERechnungBuchenCommand.ExecuteAsync(null);
        var form = Assert.IsType<BuchungBearbeiten>(seite.Unterseite);
        Assert.False(form.Bezahlt);
        foreach (var p in form.Positionen) { var steuer = p.Steuer; p.Kategorie = form.Kategorien.Single(k => k.Name == "Bürobedarf und Arbeitsmittel"); Assert.NotEmpty(steuer); }
        Assert.Equal(["19", "7"], form.Positionen.Select(p => p.Satz).Order(StringComparer.Ordinal));
        await form.SpeichernCommand.ExecuteAsync(null);
        var buchung = dienste.GetRequiredService<IBuchungen>().Alle().Single();
        Assert.Equal((12970L, 1970L, (DateOnly?)null), (buchung.Betrag.Cent, buchung.Positionen.Sum(p => p.Steuer.Cent), buchung.Datum));
        var lieferant = dienste.GetRequiredService<IStammdaten>().Kontakte().Single(k => k.IstLieferant);
        Assert.Equal(("Testfirma", "Musterstadt"), (lieferant.Name, lieferant.Ort));
    }

    [AvaloniaTheory]
    [InlineData(1100, 750, Design.Hell)]
    [InlineData(390, 800, Design.Hell)]
    [InlineData(390, 800, Design.Dunkel)]
    public async Task RechnungsseitenLassenSichZeichnen(int breite, int hoehe, Design design)
    {
        using var dienste = await MitKunde();
        dienste.GetRequiredService<Designwahl>().Aktuell = design;
        var (r, d) = (dienste.GetRequiredService<IRechnungen>(), dienste.GetRequiredService<Rechnungsdienste>());
        var heute = d.Buchen.Heute;
        Rechnung neu(int tage, decimal preis) => d.Leer() with { Datum = heute.AddDays(-tage), KundeId = 1, Posten = [d.Leer().Posten[0] with { Text = "Entwicklung einer Website\nmit allem, was dazugehört", Einzelpreis = preis }] };
        var alt = r.Speichern(neu(40, 1200));
        r.Festschreiben(alt);
        r.Zahlung(alt, heute, new(50000), 1);
        d.Mahnungen.Erstellen(d.Mahnungen.Vorlage(alt, heute));
        d.Angebote.Ausstellen(d.Angebote.Speichern(neu(3, 2400) with { GueltigBis = heute.AddDays(27) }));
        d.Angebote.Speichern(neu(0, 80) with { GueltigBis = heute.AddDays(30) });
        r.Festschreiben(r.Speichern(neu(3, 99.9m)));
        r.Speichern(neu(0, 450));

        var fenster = Zeigen(dienste, breite, hoehe, out var ansicht);
        var nr = 30;
        void bild(string name)
        {
            Bild(fenster, $"{nr++}-{name}-{breite}-{design}");
            Assert.DoesNotContain(ansicht.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.Contains("OwnLedger.") == true);
        }
        Seite<UebersichtSeite>(dienste);
        bild("uebersicht");
        var seite = Seite<RechnungenSeite>(dienste);
        bild("rechnungen");
        seite.Gewaehlt = seite.Zeilen.Single(z => z.Stand.Rechnung.Id == alt);
        await ((RechnungAnsehen)seite.Unterseite!).Dokument;
        bild("rechnung");
        ((RechnungAnsehen)seite.Unterseite!).ZahlungCommand.Execute(null);
        bild("zahlung");
        seite.Unterseite = new MahnungSchreiben(d, d.Mahnungen.Vorlage(alt, heute));
        bild("mahnung");
        var liste = new Angebotsliste(d);
        seite.Unterseite = liste;
        bild("angebote");
        seite.Unterseite = new RechnungBearbeiten(d, liste.Zeilen[0].Stand.Angebot);
        bild("angebotsentwurf");
        var angebot = new AngebotAnsehen(d, liste.Zeilen[1].Stand.Angebot.Id);
        seite.Unterseite = angebot;
        await angebot.Dokument;
        bild("angebot");
        seite.Unterseite = new RechnungBearbeiten(d, seite.Zeilen.Single(z => !z.Stand.Rechnung.Fest).Stand.Rechnung);
        bild("entwurf");
        ansicht.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Extent.Height > s.Viewport.Height).ScrollToEnd();
        bild("entwurf-unten");
        seite.Unterseite = new RechnungseinstellungenBearbeiten(d);
        bild("rechnungseinstellungen");
        var belege = Seite<BelegeSeite>(dienste);
        var ansehen = new BelegAnsehen(d.Buchen, d.Buchen.Belege.Suchen()[0]);
        belege.Unterseite = ansehen;
        await ansehen.Vorschau;
        bild("erechnung");
        fenster.Close();
    }
}
