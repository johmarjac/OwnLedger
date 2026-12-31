using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnLedger.Application.Stammdaten;
using OwnLedger.Domain;
using OwnLedger.Domain.Buchen;
using OwnLedger.Domain.Rechnungen;
using OwnLedger.Domain.Stammdaten;
using OwnLedger.Domain.Steuern;
using OwnLedger.Presentation.Buchen;
using OwnLedger.Presentation.Grundlage;
using OwnLedger.Presentation.Navigation;
using OwnLedger.Presentation.Rechnungen;
using OwnLedger.Presentation.Stammdaten;

namespace OwnLedger.Presentation.Uebersicht;

/// <summary>Ein Schritt der Ersteinrichtung oder etwas, das auf den Benutzer wartet.</summary>
public sealed record Aufgabe(string Titel, string Text, string Schaltflaeche, Func<Unterseite> Oeffnen);

public sealed record Kontozeile(string Name, string Saldo, bool Negativ);

public sealed partial class UebersichtSeite(Buchungsdienste dienste, Rechnungsdienste rechnungen) : Seite(dienste.Dialoge)
{
    public override string Titel => "Übersicht";
    public override string Symbol => "M12 3 2.500 11H5v10h5.500v-6h3v6H19V11h2.500z";
    public override int Reihenfolge => 0;

    [ObservableProperty] private IReadOnlyList<Aufgabe> _aufgaben = [];
    [ObservableProperty] private IReadOnlyList<Kontozeile> _konten = [];
    [ObservableProperty] private string _gesamt = "";
    [ObservableProperty] private bool _eingerichtet;

    public override void Laden()
    {
        rechnungen.Rechnungen.GeraetAnmelden();
        var s = dienste.Stammdaten;
        var staende = s.Kontostaende().Where(k => k.Konto.Aktiv).ToList();
        Konten = [.. staende.Select(k => new Kontozeile(k.Konto.Name, Anzeige.Euro(k.Saldo), k.Saldo.Cent < 0))];
        Gesamt = Anzeige.Euro(new(staende.Sum(k => k.Saldo.Cent)));
        Eingerichtet = staende.Count > 0;

        var aufgaben = new List<Aufgabe>();
        if (s.Unternehmen().Name.Length == 0) aufgaben.Add(new("Unternehmen eintragen", "Name, Anschrift und Steuernummer für deine Rechnungen.", "Eintragen", () => new UnternehmenBearbeiten(dienste)));
        if (s.Steuerstatus().Count == 0) aufgaben.Add(new("Steuerstatus wählen", "Kleinunternehmer oder Regelbesteuerung. Davon hängt ab, wie Umsatzsteuer gebucht wird.", "Wählen", () => new SteuerstatusBearbeiten(dienste, new(new(dienste.Heute.Year, 1, 1), Besteuerung.Kleinunternehmer, Versteuerungsart.Ist, Voranmeldung.Keine), true)));
        if (staende.Count == 0) aufgaben.Add(new("Geldkonto anlegen", "Dein Bankkonto, die Kasse oder ein Zahlungsdienst mit dem Anfangsbestand.", "Anlegen", () => new GeldkontoBearbeiten(dienste, new(0, "Bankkonto", Geldkontoart.Bank, "", default, new(dienste.Heute.Year, 1, 1)))));
        var faellig = dienste.Buchungen.Wiederholungen().Sum(w => w.Faellig(dienste.Heute).Count());
        if (faellig > 0) aufgaben.Add(new("Regelmäßige Buchungen", faellig == 1 ? "1 Termin ist fällig." : $"{faellig} Termine sind fällig.", "Ansehen", () => new WiederholungenSeite(dienste)));
        var ueberfaellig = rechnungen.Rechnungen.Alle().Where(r => r.Status(dienste.Heute) == Rechnungsstatus.Ueberfaellig).ToList();
        if (ueberfaellig.Count > 0) aufgaben.Add(new(ueberfaellig.Count == 1 ? "1 überfällige Rechnung" : $"{ueberfaellig.Count} überfällige Rechnungen", $"Offen sind {Anzeige.Euro(new(ueberfaellig.Sum(r => r.Offen.Cent)))}.",
            ueberfaellig.Count == 1 ? "Ansehen" : "Älteste ansehen", () => new RechnungAnsehen(rechnungen, ueberfaellig.MinBy(r => r.Rechnung.Faellig)!.Rechnung.Id)));
        Aufgaben = aufgaben;
    }

    [RelayCommand] private void Oeffnen(Aufgabe aufgabe) => Unterseite = aufgabe.Oeffnen();
    [RelayCommand] private void Neu(Buchungsart art) => Unterseite = dienste.Neu(art);
}
