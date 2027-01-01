using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using OwnLedger.Application.Buchen;
using OwnLedger.Application.Stammdaten;
using OwnLedger.Domain;
using OwnLedger.Domain.Buchen;
using OwnLedger.Domain.Stammdaten;
using OwnLedger.Domain.Steuern;
using OwnLedger.Presentation.Buchen;
using OwnLedger.Presentation.Einstellungen;
using OwnLedger.Presentation.Grundlage;
using OwnLedger.Presentation.Navigation;
using OwnLedger.Presentation.Stammdaten;
using OwnLedger.Presentation.Uebersicht;
using Design = OwnLedger.Presentation.Einstellungen.Design;

namespace OwnLedger.Presentation.Tests;

public partial class OberflaecheTests
{
    private sealed class TestFenster : IFensterdienst
    {
        public List<GewaehlteDatei> Dateien { get; } = [];
        public MemoryStream? Gespeichert { get; private set; }
        public string? Name { get; private set; }
        public Task<IReadOnlyList<GewaehlteDatei>> DateienOeffnen(string titel, bool mehrere, params string[] endungen) => Task.FromResult<IReadOnlyList<GewaehlteDatei>>([.. Dateien]);
        public Task<Stream?> DateiOeffnen(string titel, params string[] endungen) => Task.FromResult<Stream?>(null);
        public async Task<bool> DateiSpeichern(string titel, string vorschlag, Func<Stream, Task> schreiben) { Name = vorschlag; await schreiben(Gespeichert = new()); return true; }
        public Task<string?> OrdnerWaehlen(string titel) => Task.FromResult<string?>(null);
        public Task Kopieren(string text) => Task.CompletedTask;
    }

    private static async Task<ServiceProvider> Eingerichtet(Besteuerung besteuerung, TestFenster? fenster = null)
    {
        var dienste = Testaufbau.Verdrahten(d => { if (fenster is not null) d.AddSingleton<IFensterdienst>(fenster); });
        dienste.GetRequiredService<WurzelModell>();
        await Einrichten(dienste);
        var s = dienste.GetRequiredService<IStammdaten>();
        s.Speichern(new Unternehmen("Testfirma", "Erika Muster", "Hauptstraße 1", "12345", "Musterstadt"));
        s.Speichern(new Steuerstatus(new(2020, 1, 1), besteuerung, Versteuerungsart.Ist, Voranmeldung.Monatlich));
        s.Speichern(new Geldkonto(0, "Geschäftskonto", Geldkontoart.Bank, "", new(250_000), new(2020, 1, 1)));
        return dienste;
    }

    private static T Seite<T>(IServiceProvider dienste) where T : ISeite
    {
        var modell = dienste.GetRequiredService<HauptModell>();
        modell.Zeigen<T>();
        return Assert.IsType<T>(modell.Aktuell);
    }

    [Theory]
    [InlineData("1.234,56", 123456L)]
    [InlineData("1234,5", 123450L)]
    [InlineData("12.50", 1250L)]
    [InlineData("1.234", 123400L)]
    [InlineData("1.234.567,89 €", 123456789L)]
    [InlineData("-12,00", -1200L)]
    [InlineData("−12,00", -1200L)]
    [InlineData("0,005", null)]
    [InlineData("1.23.4", null)]
    [InlineData("12.34,56", null)]
    [InlineData("1,2,3", null)]
    [InlineData("abc", null)]
    [InlineData("", null)]
    public void BetragLesen(string text, long? cent) => Assert.Equal(cent, Anzeige.BetragLesen(text)?.Cent);

    [Fact]
    public void ZeitraeumeAmJahresanfang()
    {
        var heute = new DateOnly(2026, 1, 15);
        Assert.Equal((new DateOnly(2025, 12, 1), new DateOnly(2025, 12, 31)), BuchungenSeite.Grenzen(Buchungszeitraum.LetzterMonat, heute));
        Assert.Equal((new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31)), BuchungenSeite.Grenzen(Buchungszeitraum.LetztesJahr, heute));
        Assert.Equal((new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31)), BuchungenSeite.Grenzen(Buchungszeitraum.DieserMonat, heute));
    }

    [AvaloniaFact]
    public async Task AusgabeMitNeuemLieferantenUndBelegErfassen()
    {
        var auswahl = new TestFenster();
        auswahl.Dateien.Add(new("rechnung.pdf", "%PDF-1.7 x"u8.ToArray()));
        using var dienste = await Eingerichtet(Besteuerung.Regelbesteuerung, auswahl);
        var seite = Seite<BuchungenSeite>(dienste);
        await seite.NeuCommand.ExecuteAsync(Buchungsart.Ausgabe);
        var form = Assert.IsType<BuchungBearbeiten>(seite.Unterseite);
        Assert.False(form.Ungespeichert);
        var p = form.Positionen[0];
        p.Betrag = "119,00";
        p.Kategorie = form.Kategorien.Single(k => k.Name == "Werbung");
        Assert.Equal((Steuerfall.Steuerpflichtig, "19", "19,00"), (p.Steuerfall!.Wert, p.Satz, p.Steuer));
        p.Satz = "7";
        Assert.Equal("7,79", p.Steuer);
        p.Satz = "19";
        form.Kontakt = "Druckerei Maier";
        await form.BelegAusDateiCommand.ExecuteAsync(null);
        Assert.True(form.Ungespeichert);
        await form.SpeichernCommand.ExecuteAsync(null);
        Assert.Null(seite.Unterseite);
        var zeile = Assert.Single(seite.Zeilen);
        Assert.Equal(("Druckerei Maier", "Druckerei Maier", 1, -11900L), (zeile.Text, zeile.Kontakt, zeile.Belege, zeile.Wirkung.Cent));
        Assert.True(Assert.Single(dienste.GetRequiredService<IStammdaten>().Kontakte()).IstLieferant);

        // Wieder öffnen, mit gleichem Namen speichern: kein zweiter Kontakt. Beleg lösen wirkt erst beim Speichern.
        seite.Gewaehlt = zeile;
        form = Assert.IsType<BuchungBearbeiten>(seite.Unterseite);
        form.BelegEntfernenCommand.Execute(form.Belege[0]);
        Assert.Single(dienste.GetRequiredService<IBelege>().ZuBuchung(zeile.Id));
        form.Kontakt = "druckerei maier";
        await form.SpeichernCommand.ExecuteAsync(null);
        Assert.Empty(dienste.GetRequiredService<IBelege>().ZuBuchung(zeile.Id));
        Assert.Single(dienste.GetRequiredService<IStammdaten>().Kontakte());
    }

    [AvaloniaFact]
    public async Task FehlerhafteEingabeWirdErklaertUndNichtsAngelegt()
    {
        using var dienste = await Eingerichtet(Besteuerung.Regelbesteuerung);
        var dialog = dienste.GetRequiredService<Dialogmodell>();
        var seite = Seite<BuchungenSeite>(dienste);
        await seite.NeuCommand.ExecuteAsync(Buchungsart.Einnahme);
        var form = (BuchungBearbeiten)seite.Unterseite!;
        form.Kontakt = "Neuer Kunde";
        form.Positionen[0].Kategorie = form.Kategorien[0];
        form.Positionen[0].Betrag = "zwölf";
        await form.SpeichernCommand.ExecuteAsync(null);
        Assert.Contains("1.234,56", dialog.Meldung);
        form.Positionen[0].Betrag = "0";
        await form.SpeichernCommand.ExecuteAsync(null);
        Assert.Same(form, seite.Unterseite);
        Assert.Empty(dienste.GetRequiredService<IStammdaten>().Kontakte());
        Assert.Empty(dienste.GetRequiredService<IBuchungen>().Alle());
    }

    [AvaloniaFact]
    public async Task KleinunternehmerBuchtOhneSteuer()
    {
        using var dienste = await Eingerichtet(Besteuerung.Kleinunternehmer);
        var d = dienste.GetRequiredService<Buchungsdienste>();
        var form = d.Neu(Buchungsart.Einnahme);
        (form.Positionen[0].Betrag, form.Positionen[0].Kategorie) = ("100", form.Kategorien[0]);
        Assert.Equal((Steuerfall.Kleinunternehmer, "0,00", false), (form.Positionen[0].Steuerfall!.Wert, form.Positionen[0].Steuer, form.Positionen[0].MitSatz));
        form = d.Neu(Buchungsart.Ausgabe);
        (form.Positionen[0].Betrag, form.Positionen[0].Kategorie) = ("100", form.Kategorien[0]);
        Assert.Equal(Steuerfall.Ohne, form.Lesen().Positionen[0].Steuerfall);
    }

    [AvaloniaFact]
    public async Task FestgeschriebenesNurStornierenUndOffeneAusgabe()
    {
        using var dienste = await Eingerichtet(Besteuerung.Regelbesteuerung);
        var (b, dialog) = (dienste.GetRequiredService<IBuchungen>(), dienste.GetRequiredService<Dialogmodell>());
        var d = dienste.GetRequiredService<Buchungsdienste>();
        var form = d.Neu(Buchungsart.Ausgabe);
        (form.Positionen[0].Betrag, form.Positionen[0].Kategorie, form.Bezahlt) = ("50", form.Kategorien[0], false);
        await form.SpeichernCommand.ExecuteAsync(null);
        Assert.Contains("Belegdatum", dialog.Meldung);
        form.Belegdatum = new(2026, 1, 5);
        await form.SpeichernCommand.ExecuteAsync(null);
        var offen = Assert.Single(b.Alle());
        Assert.Null(offen.Datum);

        form = d.Oeffnen(offen.Id);
        form.Bezahlt = true;
        await form.SpeichernCommand.ExecuteAsync(null);
        b.Festschreiben(d.Heute);
        form = d.Oeffnen(offen.Id);
        Assert.False(form.Bearbeitbar);
        Assert.True(form.KannStornieren);
        var lauf = form.StornierenCommand.ExecuteAsync(null);
        dialog.Antworten[0].Befehl.Execute(null);
        await lauf;
        Assert.Equal(2, b.Alle().Count);
        Assert.Equal(250_000, dienste.GetRequiredService<IStammdaten>().Kontostaende()[0].Saldo.Cent);
    }

    [AvaloniaTheory]
    [InlineData(1100, 750, Design.Hell)]
    [InlineData(390, 800, Design.Hell)]
    [InlineData(390, 800, Design.Dunkel)]
    public async Task AlleSeitenLassenSichZeichnen(int breite, int hoehe, Design design)
    {
        using var dienste = await Eingerichtet(Besteuerung.Regelbesteuerung);
        dienste.GetRequiredService<Designwahl>().Aktuell = design;
        var (d, s) = (dienste.GetRequiredService<Buchungsdienste>(), dienste.GetRequiredService<IStammdaten>());
        long kategorie(string name) => s.Kategorien().Single(k => k.Name == name).Id;
        var kunde = s.Speichern(new Kontakt(0, "Bäckerei Sonnenschein mit einem sehr langen Namen GmbH & Co. KG", true, false, Ort: "Köln"));
        s.Speichern(new Geldkonto(0, "Kasse", Geldkontoart.Kasse, "", new(-500), new(2020, 1, 1)));
        s.Speichern(new Geschaeftsbereich(0, "Werkstatt"));
        d.Buchungen.Speichern(new Buchung(0, Buchungsart.Einnahme, d.Heute, "Website erstellt", [new(kategorie("Dienstleistungen"), null, new(119_000), Steuerfall.Steuerpflichtig, 19, new(19_000))], 1, KontaktId: kunde));
        var id = d.Buchungen.Speichern(new Buchung(0, Buchungsart.Ausgabe, d.Heute, "Druckerpapier und viele andere Dinge für das Büro, einmal im Quartal", [new(kategorie("Bürobedarf und Arbeitsmittel"), null, new(4_998), Steuerfall.Steuerpflichtig, 19, new(798))], 1));
        d.Buchungen.Speichern(new Wiederholung(0, d.Buchungen.Lesen(id) with { Text = "Hosting" }, Rhythmus.Monatlich, d.Heute.AddMonths(-2), null, 0));
        var beleg = d.Belege.Aufnehmen("Quittung.png", Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="));
        d.Belege.Zuordnen(beleg.Id, id);
        var frei = d.Belege.Aufnehmen("frei.pdf", "%PDF-1.7 y"u8.ToArray());

        var fenster = Zeigen(dienste, breite, hoehe, out var ansicht);
        var modell = dienste.GetRequiredService<HauptModell>();
        var nr = 10;
        void bild(string name)
        {
            Bild(fenster, $"{nr++}-{name}-{breite}-{design}");
            // Fehlt eine Zuordnung, zeigt Avalonia nur den Klassennamen als Text.
            Assert.DoesNotContain(ansicht.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.Contains("OwnLedger.") == true);
        }
        Seite<UebersichtSeite>(dienste);
        bild("uebersicht");
        var buchungen = Seite<BuchungenSeite>(dienste);
        bild("buchungen");
        buchungen.Gewaehlt = buchungen.Zeilen.Single(z => z.Id == id);
        bild("buchung");
        await buchungen.NeuCommand.ExecuteAsync(Buchungsart.Umbuchung);
        bild("umbuchung");
        buchungen.WiederholungenCommand.Execute(null);
        bild("wiederholungen");
        var belege = Seite<BelegeSeite>(dienste);
        bild("belege");
        var ansehen = new BelegAnsehen(d, beleg);
        belege.Unterseite = ansehen;
        await ansehen.Vorschau;
        Assert.Single(ansehen.Bilder);
        belege.Unterseite = ansehen = new BelegAnsehen(d, frei);
        await ansehen.Vorschau;
        Assert.NotNull(ansehen.Hinweis);
        bild("beleg");
        var kontakte = Seite<KontakteSeite>(dienste);
        bild("kontakte");
        kontakte.Gewaehlt = kontakte.Zeilen[0];
        bild("kontakt");
        var stamm = Seite<StammdatenSeite>(dienste);
        bild("stammdaten");
        foreach (var (name, eintrag) in new[] { ("status", stamm.Status[0]), ("konto", stamm.Konten[0]), ("bereich", stamm.Bereiche[0]), ("kategorie", stamm.Ausgaben[0]) })
        {
            stamm.OeffnenCommand.Execute(eintrag);
            bild(name);
        }
        stamm.UnternehmenBearbeitenCommand.Execute(null);
        bild("unternehmen");
        if (breite < 700)
        {
            modell.Gewaehlt = modell.Leiste[^1];
            bild("mehr");
        }
        fenster.Close();
    }

    private sealed class Texte(Func<Task<string>> lesen) : IBelegtexte
    {
        public Task Erschliessen() => Task.CompletedTask;
        public string Text(Guid beleg) => "";
        public Task<string> Zeilen(Beleg beleg) => lesen();
    }

    [AvaloniaFact]
    public async Task BelegFuelltNurLeereFelder()
    {
        var auswahl = new TestFenster();
        auswahl.Dateien.Add(new("rechnung.pdf", "%PDF-1.7 x"u8.ToArray()));
        using var dienste = await Eingerichtet(Besteuerung.Regelbesteuerung, auswahl);
        const string text = "Druckerei Maier GmbH\nRechnungsdatum 04.12.2025\nGesamtbetrag 119,00 €";
        var d = dienste.GetRequiredService<Buchungsdienste>() with { Texte = new Texte(() => Task.FromResult(text)) };

        // Aus der Belegansicht gebucht.
        var ansehen = new BelegAnsehen(d, d.Belege.Aufnehmen("rechnung.pdf", "%PDF-1.7 x"u8.ToArray()));
        await ansehen.Erkennung;
        Assert.StartsWith("Erkannt: 119,00 €, 04.12.2025, Druckerei Maier GmbH.", ansehen.Erkannt);
        var seite = Seite<BelegeSeite>(dienste);
        seite.Unterseite = ansehen;
        ansehen.BuchenCommand.Execute(Buchungsart.Ausgabe);
        var form = Assert.IsType<BuchungBearbeiten>(seite.Unterseite);
        Assert.Equal(("119,00", "Druckerei Maier GmbH", new DateTime(2025, 12, 4)), (form.Positionen[0].Betrag, form.Kontakt, form.Datum));
        form = d.Neu(Buchungsart.Ausgabe);

        // An eine leere Buchung angehängt.
        await form.BelegAusDateiCommand.ExecuteAsync(null);
        await form.Vorschlag;
        Assert.Equal(("119,00", "19,00", "Druckerei Maier GmbH", new DateTime(2025, 12, 4), new DateTime(2025, 12, 4)), (form.Positionen[0].Betrag, form.Positionen[0].Steuer, form.Kontakt, form.Datum, form.Belegdatum));
        Assert.Contains("Betrag, Datum, Lieferant", form.Vorschlagstext);

        // Eigene Eingaben bleiben, auch wenn sie erst während des Lesens kommen.
        var gelesen = new TaskCompletionSource<string>();
        d = d with { Texte = new Texte(() => gelesen.Task) };
        form = d.Neu(Buchungsart.Ausgabe);
        await form.BelegAusDateiCommand.ExecuteAsync(null);
        Assert.Contains("wird gelesen", form.Vorschlagstext);
        (form.Positionen[0].Betrag, form.Datum) = ("50,00", new(2025, 12, 20));
        gelesen.SetResult(text);
        await form.Vorschlag;
        Assert.Equal(("50,00", new DateTime(2025, 12, 20), new DateTime(2025, 12, 4)), (form.Positionen[0].Betrag, form.Datum, form.Belegdatum));
        Assert.Contains("übernommen: Datum, Lieferant.", form.Vorschlagstext);

        // Auf einem Beleg zu einer Einnahme steht oben das eigene Unternehmen, nicht der Kunde.
        form = d.Neu(Buchungsart.Einnahme);
        await form.BelegAusDateiCommand.ExecuteAsync(null);
        await form.Vorschlag;
        Assert.Equal(("119,00", ""), (form.Positionen[0].Betrag, form.Kontakt));

        // Gestörtes Lesen hält niemanden auf.
        d = d with { Texte = new Texte(() => throw new InvalidOperationException()) };
        form = d.Neu(Buchungsart.Ausgabe);
        await form.BelegAusDateiCommand.ExecuteAsync(null);
        await form.Vorschlag;
        Assert.Equal(("", ""), (form.Positionen[0].Betrag, form.Vorschlagstext));
    }

    [AvaloniaFact]
    public async Task BelegZurueckFuehrtZurBuchungMitAllenEingaben()
    {
        var auswahl = new TestFenster();
        auswahl.Dateien.Add(new("rechnung.pdf", "%PDF-1.7 x"u8.ToArray()));
        using var dienste = await Eingerichtet(Besteuerung.Regelbesteuerung, auswahl);
        var seite = Seite<BelegeSeite>(dienste);
        await seite.AusDateiCommand.ExecuteAsync(null);
        seite.Gewaehlt = Assert.Single(seite.Zeilen);
        ((BelegAnsehen)seite.Unterseite!).BuchenCommand.Execute(Buchungsart.Ausgabe);
        var form = Assert.IsType<BuchungBearbeiten>(seite.Unterseite);
        form.Text = "Bleibt stehen";
        form.BelegZeigenCommand.Execute(Assert.Single(form.Belege));
        var ansehen = Assert.IsType<BelegAnsehen>(seite.Unterseite);
        await ansehen.ExportierenCommand.ExecuteAsync(null);
        Assert.Equal("%PDF-1.7 x"u8.ToArray(), auswahl.Gespeichert!.ToArray());
        await dienste.GetRequiredService<HauptModell>().Zurueck();
        Assert.Same(form, seite.Unterseite);
        Assert.Equal("Bleibt stehen", form.Text);
        (form.Positionen[0].Betrag, form.Positionen[0].Kategorie) = ("10", form.Kategorien[0]);
        await form.SpeichernCommand.ExecuteAsync(null);
        Assert.False(Assert.Single(seite.Zeilen).OhneBuchung);
    }
}
