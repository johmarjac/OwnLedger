using OwnLedger.Application.Auswertungen;
using OwnLedger.Application.Buchen;
using OwnLedger.Application.Rechnungen;
using OwnLedger.Application.Stammdaten;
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

    public byte[] AlsCsv(Eur eur) => Vollexport.EurCsv(eur);
    public byte[] AlsCsv(Umsatzsteuer umsatzsteuer) => Vollexport.UmsatzsteuerCsv(umsatzsteuer);

    public Kleinunternehmergrenze Kleinunternehmergrenze(int jahr) => Domain.Steuern.Kleinunternehmergrenze.Berechnen(jahr, buchungen.Alle(), stammdaten.Kategorien());
}
