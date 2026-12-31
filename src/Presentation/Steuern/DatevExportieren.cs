using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnLedger.Application;
using OwnLedger.Application.Auswertungen;
using OwnLedger.Domain.Stammdaten;
using OwnLedger.Domain.Steuern;
using OwnLedger.Presentation.Buchen;
using OwnLedger.Presentation.Grundlage;
using OwnLedger.Presentation.Navigation;

namespace OwnLedger.Presentation.Steuern;

public sealed partial class Kontozeile(long id, string name, string vorgabe, string konto) : ObservableObject
{
    public long Id => id;
    public string Name => name;
    public string Vorgabe => vorgabe;
    [ObservableProperty] private string _konto = konto;
}

/// <summary>Buchungsstapel für die Steuerkanzlei, mit den Konten der Kategorien und Geldkonten.</summary>
public sealed partial class DatevExportieren : Unterseite
{
    private readonly IDatev _datev;
    private readonly Buchungsdienste _d;
    private Kontenplan _gespeichert;

    [ObservableProperty] private Auswahl<Kontenrahmen> _rahmen;
    [ObservableProperty] private string _berater;
    [ObservableProperty] private string _mandant;
    [ObservableProperty] private Auswahl<Steuerzeitraum> _zeitraum;
    [ObservableProperty] private ObservableCollection<Kontozeile> _geldkonten = [];
    [ObservableProperty] private ObservableCollection<Kontozeile> _kategorien = [];
    [ObservableProperty] private IReadOnlyList<string> _hinweise = [];
    [ObservableProperty] private string _umfang = "";

    public DatevExportieren(IDatev datev, Buchungsdienste dienste, int jahr) : base(dienste.Dialoge)
    {
        (_datev, _d, _gespeichert) = (datev, dienste, datev.Plan());
        _rahmen = AlleRahmen.First(r => r.Wert == _gespeichert.Rahmen);
        (_berater, _mandant) = (_gespeichert.Berater, _gespeichert.Mandant);
        Steuerzeitraum[] alle = [new(jahr, Voranmeldung.Keine, 0), .. Enumerable.Range(1, 4).Select(n => new Steuerzeitraum(jahr, Voranmeldung.Vierteljaehrlich, n)), .. Enumerable.Range(1, 12).Select(n => new Steuerzeitraum(jahr, Voranmeldung.Monatlich, n))];
        Zeitraeume = [.. alle.Select(z => new Auswahl<Steuerzeitraum>(z, z.Name))];
        _zeitraum = Zeitraeume[0];
        KontenZeigen(_gespeichert);
        Rechnen();
    }

    public override string Titel => "DATEV-Export";
    public Auswahl<Kontenrahmen>[] AlleRahmen { get; } = [new(Kontenrahmen.Skr03, "SKR03"), new(Kontenrahmen.Skr04, "SKR04")];
    public IReadOnlyList<Auswahl<Steuerzeitraum>> Zeitraeume { get; }

    public override bool Ungespeichert => Inhalt(Lesen()) != Inhalt(_gespeichert);

    // Beim Schließen setzt die Auswahlliste ihren Wert kurz auf leer.
    partial void OnZeitraumChanged(Auswahl<Steuerzeitraum> value) { if (value is not null) Rechnen(); }

    // Eigene Kontonummern gelten nur in ihrem Kontenrahmen.
    partial void OnRahmenChanged(Auswahl<Kontenrahmen> value) { if (value is not null) KontenZeigen(value.Wert == _gespeichert.Rahmen ? _gespeichert : new(value.Wert)); }

    private static string Inhalt(Kontenplan p)
    {
        static string konten(IReadOnlyDictionary<long, string>? d) => string.Join(',', (d ?? new Dictionary<long, string>()).OrderBy(x => x.Key).Select(x => $"{x.Key}={x.Value}"));
        return $"{p.Rahmen}|{p.Berater}|{p.Mandant}|{konten(p.Kategorien)}|{konten(p.Geldkonten)}";
    }

    private void KontenZeigen(Kontenplan plan)
    {
        var geldkonten = _d.Stammdaten.Geldkonten();
        Geldkonten = [.. geldkonten.Select(k => new Kontozeile(k.Id, k.Name, plan.Vorgabe(k, geldkonten), plan.Konto(k, geldkonten)))];
        Kategorien = [.. _d.Stammdaten.Kategorien().OrderBy(k => k.Richtung).ThenBy(k => k.Name, StringComparer.CurrentCulture).Select(k =>
        {
            var fall = k.Richtung == Buchungsrichtung.Einnahme && k.Steuerfall == Steuerfall.Steuerpflichtig && _d.IstKleinunternehmer(_d.Heute) ? Steuerfall.Kleinunternehmer : k.Steuerfall;
            return new Kontozeile(k.Id, k.Name, plan.Vorgabe(k, fall, k.Satz, _d.Heute.Year), plan.Konto(k, fall, k.Satz, _d.Heute.Year));
        })];
    }

    /// <summary>Nur abweichende Konten werden gespeichert. Bei den anderen bestimmt weiter der Steuerfall der Buchung das Konto.</summary>
    private Kontenplan Lesen()
    {
        static Dictionary<long, string>? abweichend(IEnumerable<Kontozeile> zeilen) =>
            zeilen.Where(z => z.Konto.Trim().Length > 0 && z.Konto.Trim() != z.Vorgabe).ToDictionary(z => z.Id, z => z.Konto.Trim()) is { Count: > 0 } d ? d : null;
        return new(Rahmen.Wert, Berater.Trim(), Mandant.Trim(), abweichend(Kategorien), abweichend(Geldkonten));
    }

    private void Rechnen()
    {
        var stapel = _datev.Berechnen(Zeitraum.Wert);
        Umfang = stapel.Zeilen.Count switch { 0 => "In diesem Zeitraum gibt es keine Zahlungen.", 1 => "Eine Buchungszeile.", var n => $"{n} Buchungszeilen." };
        Hinweise = stapel.OhneKonto.Count == 0 ? stapel.Hinweise : [$"Noch ohne Konto: {string.Join(", ", stapel.OhneKonto)}.", .. stapel.Hinweise];
    }

    private void Uebernehmen()
    {
        var plan = Lesen();
        if (Ungespeichert) _datev.Speichern(plan);
        _gespeichert = plan;
        KontenZeigen(plan);
        Rechnen();
    }

    [RelayCommand]
    private Task Speichern() => Ausfuehren(() =>
    {
        Uebernehmen();
        Dialoge.Melden("Gespeichert.");
        return Task.CompletedTask;
    });

    [RelayCommand]
    private Task Exportieren() => Ausfuehren(async () =>
    {
        Uebernehmen();
        var z = Zeitraum.Wert;
        var inhalt = _datev.Schreiben(z);
        // Der Import erkennt die Datei am Anfang ihres Namens.
        await _d.Fenster.DateiSpeichern("Buchungsstapel speichern", $"EXTF_Buchungsstapel_{z.Von:yyyyMMdd}_{z.Bis:yyyyMMdd}.csv", async ziel => await ziel.WriteAsync(inhalt));
    });
}
