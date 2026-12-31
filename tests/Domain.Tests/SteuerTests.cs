using OwnLedger.Domain;
using OwnLedger.Domain.Buchen;
using OwnLedger.Domain.Rechnungen;
using OwnLedger.Domain.Stammdaten;
using OwnLedger.Domain.Steuern;

namespace OwnLedger.Domain.Tests;

/// <summary>Beispielfälle, von Hand gerechnet. Gesetzesstand 31.12.2026.</summary>
public class SteuerTests
{
    private const long Umsatz = 1, Buero = 2, Bewirtung = 3, Geschenk = 4, UstZahlung = 5, Anlage = 6, Erstattung = 7, Verpflegung = 8, Gwg = 9;

    private static readonly Kategorie[] Kategorien =
    [
        new(Umsatz, "Umsatz", Buchungsrichtung.Einnahme, EurPosten.Betriebseinnahmen),
        new(Anlage, "Anlage", Buchungsrichtung.Einnahme, EurPosten.AnlagenVerkauf),
        new(Erstattung, "Erstattung", Buchungsrichtung.Einnahme, EurPosten.UmsatzsteuerErstattung),
        new(Buero, "Büro", Buchungsrichtung.Ausgabe, EurPosten.Arbeitsmittel),
        new(Bewirtung, "Bewirtung", Buchungsrichtung.Ausgabe, EurPosten.Bewirtung, AbzugProzent: 70),
        new(Geschenk, "Geschenk", Buchungsrichtung.Ausgabe, EurPosten.Geschenke, AbzugProzent: 0, Vorsteuer: false),
        new(UstZahlung, "USt", Buchungsrichtung.Ausgabe, EurPosten.UmsatzsteuerZahlung, Steuerfall.Ohne, 0, Vorsteuer: false),
        new(Verpflegung, "Verpflegung", Buchungsrichtung.Ausgabe, EurPosten.Verpflegung, Steuerfall.Ohne, 0, Vorsteuer: false),
        new(Gwg, "GWG", Buchungsrichtung.Ausgabe, EurPosten.Gwg),
    ];

    private static Steuerstatus[] Regel(Versteuerungsart art) => [new(new(2025, 1, 1), Besteuerung.Regelbesteuerung, art, Voranmeldung.Monatlich)];
    private static readonly Steuerstatus[] Klein = [new(new(2025, 1, 1), Besteuerung.Kleinunternehmer, Versteuerungsart.Ist, Voranmeldung.Keine)];

    private static long _id;
    private static DateOnly T(string t) => DateOnly.ParseExact(t, "dd.MM.yyyy", null);

    private static Buchung B(Buchungsart art, string? datum, decimal euro, long kategorie, Steuerfall fall = Steuerfall.Steuerpflichtig, decimal satz = 19, int privat = 0, string? beleg = null, string? leistung = null, long? rechnung = null) =>
        new(++_id, art, datum is null ? null : T(datum), "x", [new(kategorie, null, Geldbetrag.AusEuro(euro), fall, satz, Steuerrechnung.Fuer(fall, Geldbetrag.AusEuro(euro), satz), privat)],
            Belegdatum: beleg is null ? null : T(beleg), Leistungsdatum: leistung is null ? null : T(leistung), RechnungId: rechnung);

    private static Buchung Ein(string datum, decimal euro, Steuerfall fall = Steuerfall.Steuerpflichtig, decimal satz = 19, string? leistung = null) => B(Buchungsart.Einnahme, datum, euro, Umsatz, fall, satz, leistung: leistung);
    private static Buchung Aus(string? datum, decimal euro, long kategorie = Buero, Steuerfall fall = Steuerfall.Steuerpflichtig, decimal satz = 19, int privat = 0, string? beleg = null, string? leistung = null) => B(Buchungsart.Ausgabe, datum, euro, kategorie, fall, satz, privat, beleg, leistung);

    private static Dictionary<string, (decimal Betrag, decimal Nicht)> EurVon(Steuerstatus[] status, params Buchung[] buchungen) =>
        Eur.Berechnen(2026, buchungen, Kategorien, status).Zeilen.ToDictionary(z => z.Feld.Schluessel, z => (z.Betrag.Euro, z.NichtAbziehbar.Euro));

    private static Umsatzsteuer Ust(int monat, Steuerstatus[] status, Buchung[] buchungen, params Rechnungsumsatz[] rechnungen) =>
        Umsatzsteuer.Berechnen(new(2026, Voranmeldung.Monatlich, monat), buchungen, rechnungen, Kategorien, status);

    private static (UstFeld, decimal?, decimal?)[] Felder(Umsatzsteuer u) => [.. u.Zeilen.Select(z => (z.Feld, z.Grundlage?.Euro, z.Steuer?.Euro))];

    private static Rechnung R(long id, string datum, string leistung, decimal netto, Steuerfall fall = Steuerfall.Steuerpflichtig) =>
        new(id, T(datum), T(leistung), null, 14, fall, [new("x", 1, Einheit.Stueck, netto, 19, Umsatz)], Nummer: "R" + id, Fest: true);

    private static Buchung Zahlung(Rechnung r, string tag, decimal euro)
    {
        var teile = r.Aufteilen(Geldbetrag.AusEuro(euro), []);
        return new(++_id, Buchungsart.Einnahme, T(tag), "Zahlung", [.. teile.Select(a => new Position(a.KategorieId, null, a.Brutto, r.Steuerfall, a.Satz, a.Steuer))], RechnungId: r.Id);
    }

    [Fact]
    public void EurTrenntNettoUndUmsatzsteuer()
    {
        var e = Eur.Berechnen(2026,
        [
            Ein("10.01.2026", 1190), Ein("11.01.2026", 107, satz: 7), Ein("12.01.2026", 500, Steuerfall.LeistungEu, 0),
            Aus("13.01.2026", 119), Aus("14.01.2026", 119, privat: 50), Aus("20.02.2026", 171, UstZahlung, Steuerfall.Ohne, 0),
            Ein("31.12.2025", 5000), Aus("01.01.2027", 700), Aus(null, 119, beleg: "01.05.2026"),
        ], Kategorien, Regel(Versteuerungsart.Ist));
        var z = e.Zeilen.ToDictionary(z => z.Feld.Schluessel, z => z.Betrag.Euro);
        Assert.Equal((1100m, 500m, 197m), (z[Eur.Steuerpflichtig], z[Eur.Steuerfrei], z[Eur.Umsatzsteuer]));
        // 100 + 50 netto, 19 + 9,50 Vorsteuer
        Assert.Equal((150m, 28.5m, 171m), (z["Arbeitsmittel"], z[Eur.Vorsteuer], z["UmsatzsteuerZahlung"]));
        Assert.Equal((1797m, 349.5m, 1447.5m), (e.Einnahmen.Euro, e.Ausgaben.Euro, e.Gewinn.Euro));
    }

    [Fact]
    public void KleinunternehmerBuchtBruttoOhneVorsteuer()
    {
        var z = EurVon(Klein, Ein("10.01.2026", 1000, Steuerfall.Kleinunternehmer, 0), Aus("13.01.2026", 119), Aus("13.01.2026", 100, Bewirtung));
        Assert.Equal((1000m, 0m), z[Eur.Kleinunternehmer]);
        Assert.Equal((119m, 0m), z["Arbeitsmittel"]);
        Assert.Equal((70m, 30m), z["Bewirtung"]);
        Assert.False(z.ContainsKey(Eur.Vorsteuer));
    }

    [Fact]
    public void BewirtungUndGeschenkeSindNurBegrenztAbziehbar()
    {
        // § 4 Abs. 5 Nr. 1 und 2 EStG. Die Vorsteuer aus der Bewirtung bleibt voll abziehbar.
        var z = EurVon(Regel(Versteuerungsart.Ist), Aus("13.01.2026", 119, Bewirtung), Aus("13.01.2026", 60, Geschenk, Steuerfall.Ohne, 0));
        Assert.Equal((70m, 30m), z["Bewirtung"]);
        Assert.Equal((19m, 0m), z[Eur.Vorsteuer]);
        Assert.Equal((0m, 60m), z["Geschenke"]);
    }

    [Fact]
    public void AbweichendesSteuerjahrZaehltUndWirdVorgeschlagen()
    {
        var zahlung = Aus("08.01.2026", 300, UstZahlung, Steuerfall.Ohne, 0);
        Assert.Contains(Eur.Berechnen(2026, [zahlung], Kategorien, Klein).Hinweise, h => h.Contains("§ 11 EStG"));
        var zugeordnet = zahlung with { EurJahr = 2025 };
        Assert.Empty(Eur.Berechnen(2026, [zugeordnet], Kategorien, Klein).Posten);
        Assert.Equal(300, Eur.Berechnen(2025, [zugeordnet], Kategorien, Klein).Ausgaben.Euro);
        Assert.Contains(Eur.Berechnen(2026, [Aus("08.02.2026", 1000, Gwg)], Kategorien, Regel(Versteuerungsart.Ist)).Hinweise, h => h.Contains("800 €"));
        Assert.DoesNotContain(Eur.Berechnen(2026, [Aus("08.02.2026", 952, Gwg)], Kategorien, Regel(Versteuerungsart.Ist)).Hinweise, h => h.Contains("800 €"));
    }

    [Fact]
    public void StornoHebtSichInAllenAuswertungenAuf()
    {
        var b = Aus("13.01.2026", 119, privat: 30);
        Buchung[] alle = [b, b.Storno()];
        Assert.All(Eur.Berechnen(2026, alle, Kategorien, Regel(Versteuerungsart.Ist)).Zeilen, z => Assert.Equal(0, z.Betrag.Cent));
        Assert.Equal(0, Ust(1, Regel(Versteuerungsart.Ist), alle).Zahllast.Cent);
    }

    [Fact]
    public void VoranmeldungRundetDieGrundlageAufVolleEuro()
    {
        var u = Ust(1, Regel(Versteuerungsart.Ist), [Ein("10.01.2026", 1190.90m), Ein("20.01.2026", 1), Ein("21.01.2026", 107, satz: 7), Ein("01.02.2026", 1190), Aus("13.01.2026", 59.5m)]);
        // 1000,76 + 0,84 = 1001,60 netto
        Assert.Equal([(UstFeld.Umsatz19, 1001m, 190.19m), (UstFeld.Umsatz7, 100m, 7m), (UstFeld.Vorsteuer, null, 9.5m)], Felder(u));
        Assert.Equal(187.69m, u.Zahllast.Euro);
    }

    [Fact]
    public void IstVersteuerungFolgtDerZahlungSollDerLeistung()
    {
        var r = R(1, "05.02.2026", "31.01.2026", 1000);
        Buchung[] zahlungen = [Zahlung(r, "10.03.2026", 1190)];
        Rechnungsumsatz u = new(r);
        Assert.Equal([0m, 0m, 190m], new[] { 1, 2, 3 }.Select(m => Ust(m, Regel(Versteuerungsart.Ist), zahlungen, u).Zahllast.Euro));
        Assert.Equal([190m, 0m, 0m], new[] { 1, 2, 3 }.Select(m => Ust(m, Regel(Versteuerungsart.Soll), zahlungen, u).Zahllast.Euro));
        // Wechsel zum 1.2.: Die Leistung lag noch in der Ist-Zeit, also zählt die Zahlung. Nichts wird doppelt oder gar nicht erfasst.
        Steuerstatus[] wechsel = [.. Regel(Versteuerungsart.Ist), new(new(2026, 2, 1), Besteuerung.Regelbesteuerung, Versteuerungsart.Soll, Voranmeldung.Monatlich)];
        Assert.Equal([0m, 0m, 190m], new[] { 1, 2, 3 }.Select(m => Ust(m, wechsel, zahlungen, u).Zahllast.Euro));
    }

    [Fact]
    public void SollVersteuerungErfasstAnzahlungAusfallUndStorno()
    {
        var soll = Regel(Versteuerungsart.Soll);
        var r = R(1, "31.03.2026", "31.03.2026", 1000);
        // § 13 Abs. 1 Nr. 1a Satz 4 UStG: Anzahlung im Januar, Rest mit der Leistung im März.
        Buchung[] zahlungen = [Zahlung(r, "15.01.2026", 595)];
        Assert.Equal((95m, 95m), (Ust(1, soll, zahlungen, new Rechnungsumsatz(r)).Zahllast.Euro, Ust(3, soll, zahlungen, new Rechnungsumsatz(r)).Zahllast.Euro));
        // § 17 UStG: Ausfall im Mai mindert im Mai. Ein Storno danach nur noch den Rest.
        var ausfall = new Rechnungsumsatz(r, null, new(59500), T("10.05.2026"));
        Assert.Equal(-95m, Ust(5, soll, zahlungen, ausfall).Zahllast.Euro);
        Assert.Equal(-95m, Ust(6, soll, zahlungen, ausfall with { StorniertAm = T("01.06.2026") }).Zahllast.Euro);
        // Storno vor der Leistung: Es zählen nur die Zahlungen.
        var frueh = new Rechnungsumsatz(r, T("01.02.2026"));
        Buchung[] zurueck = [.. zahlungen, Zahlung(r, "05.02.2026", -595)];
        Assert.Equal([95m, -95m, 0m], new[] { 1, 2, 3 }.Select(m => Ust(m, soll, zurueck, frueh).Zahllast.Euro));
    }

    [Fact]
    public void EuUmsaetzeZaehlenOhneRuecksichtAufDieZahlung()
    {
        // § 18b UStG
        var ist = Regel(Versteuerungsart.Ist);
        var leistung = R(1, "10.03.2026", "20.01.2026", 1000, Steuerfall.LeistungEu);
        var lieferung = R(2, "10.05.2026", "20.01.2026", 500, Steuerfall.LieferungEu);
        Buchung[] zahlung = [Zahlung(leistung, "01.04.2026", 1000)];
        Assert.Equal([(UstFeld.LeistungEu, 1000m, null)], Felder(Ust(1, ist, zahlung, new(leistung), new(lieferung))));
        Assert.Equal([(UstFeld.LieferungEu, 500m, null)], Felder(Ust(2, ist, zahlung, new(leistung), new(lieferung))));
        Assert.Empty(Ust(4, ist, zahlung, new(leistung), new(lieferung)).Posten);
    }

    [Fact]
    public void ReverseChargeIstSteuerUndVorsteuerZugleich()
    {
        Buchung[] b = [Aus("10.02.2026", 100, fall: Steuerfall.ReverseChargeEu, beleg: "05.02.2026", leistung: "31.01.2026"), Aus("10.02.2026", 200.99m, fall: Steuerfall.ErwerbEu, beleg: "05.01.2026")];
        var u = Ust(1, Regel(Versteuerungsart.Ist), b);
        Assert.Equal([(UstFeld.Erwerb19, 200m, 38m), (UstFeld.ReverseChargeEu, 100m, 19m), (UstFeld.VorsteuerErwerb, null, 38.19m), (UstFeld.VorsteuerReverseCharge, null, 19m)], Felder(u));
        // Kleinunternehmer schulden die Steuer ebenfalls, ziehen aber keine Vorsteuer ab.
        var k = Ust(1, Klein, b);
        Assert.Equal(57m, k.Zahllast.Euro);
        Assert.Contains(k.Hinweise, h => h.Contains("§ 18 Abs. 4a"));
        // In der EÜR steht nur das Gezahlte.
        Assert.Equal(300.99m, EurVon(Regel(Versteuerungsart.Ist), b)["Arbeitsmittel"].Betrag);
    }

    [Theory]
    [InlineData(null, "20.02.2026", "20.01.2026", 2)] // offen: Rechnung im Februar
    [InlineData("05.03.2026", "20.01.2026", "20.02.2026", 2)] // Leistung nach der Rechnung
    [InlineData("25.01.2026", "20.01.2026", "20.02.2026", 1)] // Anzahlung mit Rechnung
    [InlineData("25.01.2026", null, null, 1)]
    public void VorsteuerBrauchtRechnungUndLeistung(string? gezahlt, string? rechnung, string? leistung, int monat)
    {
        Buchung[] b = [Aus(gezahlt, 119, beleg: rechnung, leistung: leistung)];
        for (var m = 1; m <= 3; m++) Assert.Equal(m == monat ? -19m : 0m, Ust(m, Regel(Versteuerungsart.Ist), b).Zahllast.Euro);
    }

    [Fact]
    public void ZeitraeumeUndFristen()
    {
        Steuerzeitraum q4 = new(2026, Voranmeldung.Vierteljaehrlich, 4);
        Assert.Equal((T("01.10.2026"), T("31.12.2026")), (q4.Von, q4.Bis));
        Assert.Equal(T("11.01.2027"), q4.Faellig(false)); // der 10. ist ein Sonntag
        Assert.Equal(T("10.02.2027"), q4.Faellig(true));
        Assert.Equal(new(2025, Voranmeldung.Vierteljaehrlich, 4), new Steuerzeitraum(2026, Voranmeldung.Vierteljaehrlich, 1).Davor);
        Assert.Equal(new(2026, Voranmeldung.Vierteljaehrlich, 2), Steuerzeitraum.Fuer(T("30.06.2026"), Voranmeldung.Vierteljaehrlich));
        Assert.Equal(T("31.12.2026"), new Steuerzeitraum(2026, Voranmeldung.Keine, 0).Bis);
    }

    [Theory]
    [InlineData(25_000, 0, Grenzstufe.Ruhig)]
    [InlineData(25_000.01, 0, Grenzstufe.Ueberschritten)]
    [InlineData(0, 19_999.99, Grenzstufe.Ruhig)]
    [InlineData(0, 20_000, Grenzstufe.Nah)]
    [InlineData(0, 25_000.01, Grenzstufe.Ueberschritten)]
    public void GrenzenDerKleinunternehmer(double vorjahr, double laufend, Grenzstufe stufe)
    {
        // § 19 Abs. 1 und 2 UStG. Anlageverkäufe und nicht steuerbare Einnahmen zählen nicht mit.
        List<Buchung> b = [B(Buchungsart.Einnahme, "01.05.2026", 90_000, Anlage, Steuerfall.Kleinunternehmer, 0), Ein("01.05.2026", 90_000, Steuerfall.Ohne, 0)];
        if (vorjahr > 0) b.Add(Ein("01.05.2025", (decimal)vorjahr, Steuerfall.Kleinunternehmer, 0));
        if (laufend > 0) b.Add(Ein("01.05.2026", (decimal)laufend, Steuerfall.Kleinunternehmer, 0));
        var g = Kleinunternehmergrenze.Berechnen(2026, b, Kategorien);
        Assert.Equal((stufe, false), (g.Stufe, g.SofortUeberschritten));
        Assert.True(Kleinunternehmergrenze.Berechnen(2026, [Ein("01.05.2026", 100_000.01m, Steuerfall.Kleinunternehmer, 0)], Kategorien).SofortUeberschritten);
    }

    [Fact]
    public void JederPostenHatGenauEinFeldInDerEur()
    {
        Assert.Equal(Eur.Felder.Count, Eur.Felder.Select(f => f.Schluessel).Distinct().Count());
        Assert.All(Enum.GetNames<EurPosten>().Where(n => n is not (nameof(EurPosten.Betriebseinnahmen) or nameof(EurPosten.Anlagekauf))), n => Assert.Contains(Eur.Felder, f => f.Schluessel == n));
    }

    [Fact]
    public void FormularstellenJeJahr()
    {
        string eur(EurPosten posten, int jahr) => Eur.Felder.Single(f => f.Schluessel == posten.ToString()).Stelle(jahr);
        Assert.Equal(("Zeile 64", "Zeile 63"), (eur(EurPosten.Bewirtung, 2026), eur(EurPosten.Bewirtung, 2025)));
        Assert.Equal(("Zeile 30", "Zeile 29"), (eur(EurPosten.Fremdleistungen, 2026), eur(EurPosten.Fremdleistungen, 2025)));
        Assert.Equal(("Zeile 18", "Zeile 18"), (eur(EurPosten.UmsatzsteuerErstattung, 2026), eur(EurPosten.UmsatzsteuerErstattung, 2025)));
        Assert.Equal(("Zeilen 56 bis 57", "Zeilen 55 bis 56"), (eur(EurPosten.Schuldzinsen, 2026), eur(EurPosten.Schuldzinsen, 2025)));
        Assert.Equal("", eur(EurPosten.Bewirtung, 2027));
        Assert.All(Eur.Felder, f => Assert.NotEqual("", f.Stelle(2026)));

        var monat = new Steuerzeitraum(2027, Voranmeldung.Monatlich, 1);
        Assert.Equal("Kennzahl 81, Zeile 13", UstFeld.Umsatz19.Stelle(monat));
        Assert.All(Enum.GetValues<UstFeld>(), f => Assert.NotEqual("", f.Stelle(monat)));
        // Die Jahreserklärung und nicht hinterlegte Jahre bekommen keine geratene Angabe.
        Assert.Equal("", UstFeld.Umsatz19.Stelle(new(2026, Voranmeldung.Keine, 0)));
        Assert.Equal("", UstFeld.Umsatz19.Stelle(monat with { Jahr = 2028 }));
    }
}
