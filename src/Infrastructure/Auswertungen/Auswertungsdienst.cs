using OwnLedger.Application.Auswertungen;
using OwnLedger.Application.Buchen;
using OwnLedger.Application.Rechnungen;
using OwnLedger.Application.Stammdaten;
using OwnLedger.Domain.Stammdaten;
using OwnLedger.Domain.Steuern;
using OwnLedger.Infrastructure.Daten;

namespace OwnLedger.Infrastructure.Auswertungen;

/// <summary>Holt die Daten und überlässt das Rechnen der Domäne.</summary>
public sealed class Auswertungsdienst(Datenbank datenbank, IBuchungen buchungen, IStammdaten stammdaten, IRechnungen rechnungen, IAnlagen anlagen, TimeProvider uhr) : IAuswertungen
{
    private const string Schluessel = "auswertungen";

    public Auswertungseinstellungen Einstellungen() => datenbank.Lesen(a => a.Einstellung(Schluessel)) is { } json ? Werte.AusJson<Auswertungseinstellungen>(json) : new();

    public void Speichern(Auswertungseinstellungen e) => datenbank.Schreiben(a =>
    {
        a.Einstellen(Schluessel, Werte.AlsJson(e));
        a.Protokollieren("geändert", "einstellung", Schluessel, Werte.AlsJson(e));
    });

    public IReadOnlyList<int> Jahre() =>
        [.. buchungen.Alle().SelectMany(b => new[] { b.Datum?.Year, b.EurJahr }).OfType<int>().Append(uhr.GetLocalNow().Year).Distinct().OrderDescending()];

    public Eur Eur(int jahr) => Domain.Steuern.Eur.Berechnen(jahr, buchungen.Alle(), stammdaten.Kategorien(), stammdaten.Steuerstatus(), anlagen.Alle());

    public Umsatzsteuer Umsatzsteuer(Steuerzeitraum zeitraum)
    {
        var alle = rechnungen.Alle();
        var stornos = alle.Where(r => r.Rechnung is { IstStorno: true, Fest: true }).ToDictionary(r => r.Rechnung.StornoVon!.Value, r => r.Rechnung.Datum);
        return Domain.Steuern.Umsatzsteuer.Berechnen(zeitraum, buchungen.Alle(),
            [.. alle.Where(r => r.Rechnung is { Fest: true, IstStorno: false }).Select(r => new Rechnungsumsatz(r.Rechnung, stornos.TryGetValue(r.Rechnung.Id, out var tag) ? tag : null, r.Ausgebucht, r.AusgebuchtAm))],
            stammdaten.Kategorien(), stammdaten.Steuerstatus());
    }

    public ZusammenfassendeMeldung Zusammenfassend(Steuerzeitraum zeitraum)
    {
        var kontakte = stammdaten.Kontakte().ToDictionary(k => k.Id);
        var ausRechnung = rechnungen.Alle().Where(r => r.Rechnung.Fest).ToDictionary(r => r.Rechnung.Id, r => r.Rechnung.Empfaenger!);
        var ausBuchung = buchungen.Alle().Where(b => b.KontaktId is not null).ToDictionary(b => b.Id, b => kontakte[b.KontaktId!.Value]);
        (string, string) kunde(UstPosten p) =>
            (p.RechnungId is { } r ? ausRechnung.GetValueOrDefault(r) : p.BuchungId is { } b ? ausBuchung.GetValueOrDefault(b) : null) is { } k ? (k.Name, k.UstId) : (p.Text, "");
        var quartal = Steuerzeitraum.Fuer(zeitraum.Bis, Voranmeldung.Vierteljaehrlich);
        var lieferungen = new List<Domain.Geldbetrag>();
        for (var i = 0; i < 5; i++, quartal = quartal.Davor) lieferungen.Add(new(Umsatzsteuer(quartal).Posten.Where(p => p.Feld == UstFeld.LieferungEu).Sum(p => p.Grundlage.Cent)));
        return ZusammenfassendeMeldung.Berechnen(Umsatzsteuer(zeitraum), kunde, lieferungen, stammdaten.Steuerstatus());
    }

    public byte[] AlsCsv(Eur eur) => Vollexport.EurCsv(eur);
    public byte[] AlsCsv(Umsatzsteuer umsatzsteuer) => Vollexport.UmsatzsteuerCsv(umsatzsteuer);
    public byte[] AlsCsv(ZusammenfassendeMeldung meldung) => Vollexport.MeldungCsv(meldung);

    public Kleinunternehmergrenze Kleinunternehmergrenze(int jahr) => Domain.Steuern.Kleinunternehmergrenze.Berechnen(jahr, buchungen.Alle(), stammdaten.Kategorien());
}
