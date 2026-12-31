using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnLedger.Application.Auswertungen;
using OwnLedger.Application.Bank;
using OwnLedger.Application.Stammdaten;
using OwnLedger.Domain;
using OwnLedger.Domain.Buchen;
using OwnLedger.Domain.Rechnungen;
using OwnLedger.Domain.Stammdaten;
using OwnLedger.Domain.Steuern;
using OwnLedger.Presentation.Anlagen;
using OwnLedger.Presentation.Bank;
using OwnLedger.Presentation.Buchen;
using OwnLedger.Presentation.Grundlage;
using OwnLedger.Presentation.Navigation;
using OwnLedger.Presentation.Rechnungen;
using OwnLedger.Presentation.Stammdaten;
using OwnLedger.Presentation.Steuern;

namespace OwnLedger.Presentation.Uebersicht;

/// <summary>Ein Schritt der Ersteinrichtung oder etwas, das auf den Benutzer wartet.</summary>
public sealed record Aufgabe(string Titel, string Text, string Schaltflaeche, Func<Unterseite> Oeffnen);

public sealed record Kachelzeile(string Name, string Wert, bool Negativ = false, bool Fett = false);

/// <summary>Feste Kachel, die sich ausblenden lässt.</summary>
public sealed record Kachel(string Id, string Titel, IReadOnlyList<Kachelzeile> Zeilen, string Hinweis = "", bool Dringend = false);

public sealed partial class UebersichtSeite(Buchungsdienste dienste, Rechnungsdienste rechnungen, IAuswertungen auswertungen, IBankimport bank, IAnlagen anlagen) : Seite(dienste.Dialoge)
{
    public override string Titel => "Übersicht";
    public override string Symbol => "M12 3 2.500 11H5v10h5.500v-6h3v6H19V11h2.500z";
    public override int Reihenfolge => 0;

    [ObservableProperty] private IReadOnlyList<Aufgabe> _aufgaben = [];
    [ObservableProperty] private IReadOnlyList<Kachel> _kacheln = [];
    [ObservableProperty] private bool _eingerichtet;

    public override void Laden()
    {
        rechnungen.Rechnungen.GeraetAnmelden();
        var s = dienste.Stammdaten;
        var staende = s.Kontostaende().Where(k => k.Konto.Aktiv).ToList();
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
        var umsaetze = bank.Offene().Count;
        if (umsaetze > 0) aufgaben.Add(new("Kontoumsätze zuordnen", umsaetze == 1 ? "1 Umsatz ist noch nicht gebucht." : $"{umsaetze} Umsätze sind noch nicht gebucht.", "Zuordnen", () => new UmsaetzeZuordnen(bank, rechnungen)));
        foreach (var kauf in anlagen.OhneAnlage().Take(3))
            aufgaben.Add(new("Anschaffung abschreiben", $"„{kauf.Text}“ steht noch nicht im Anlagenverzeichnis.", "Erfassen", () => new AnlageBearbeiten(anlagen, dienste, anlagen.Vorlage(kauf))));
        Aufgaben = aufgaben;

        var weg = auswertungen.Einstellungen().Ausgeblendet ?? [];
        Kacheln = Eingerichtet ? [.. Kachelauswahl.Alle.Where(k => !weg.Contains(k.Wert)).Select(k => Kachel(k.Wert, k.Name, staende)).OfType<Kachel>()] : [];
    }

    private Kachel? Kachel(string id, string titel, IReadOnlyList<Kontostand> staende)
    {
        var heute = dienste.Heute;
        static Kachelzeile zeile(string name, Geldbetrag betrag, bool fett = false) => new(name, Anzeige.Euro(betrag), betrag.Cent < 0, fett);
        switch (id)
        {
            case Kachelauswahl.Konten:
                return new(id, titel, [.. staende.Select(k => zeile(k.Konto.Name, k.Saldo)), zeile("Gesamt", new(staende.Sum(k => k.Saldo.Cent)), true)]);
            case Kachelauswahl.Jahr:
                var eur = auswertungen.Eur(heute.Year);
                return new(id, $"Gewinn {heute.Year}", [zeile("Einnahmen", eur.Einnahmen), zeile("Ausgaben", eur.Ausgaben), zeile("Vorläufiger Gewinn", eur.Gewinn, true)], "Nach EÜR, mit den Abschreibungen für das ganze Jahr.");
            case Kachelauswahl.Rechnungen:
                var offen = rechnungen.Rechnungen.Alle().Where(r => r.Offen.Cent > 0).ToList();
                var spaet = new Geldbetrag(offen.Where(r => r.Status(heute) == Rechnungsstatus.Ueberfaellig).Sum(r => r.Offen.Cent));
                return new(id, titel, [zeile("Offen", new(offen.Sum(r => r.Offen.Cent)), true), .. spaet.Cent > 0 ? [new Kachelzeile("Davon überfällig", Anzeige.Euro(spaet), true)] : Array.Empty<Kachelzeile>()]);
            case Kachelauswahl.Umsatzsteuer:
                if (Steuerstatus.Am(dienste.Stammdaten.Steuerstatus(), heute) is not { Besteuerung: Besteuerung.Regelbesteuerung } status) return null;
                var jetzt = Steuerzeitraum.Fuer(heute, status.Voranmeldung);
                var davor = jetzt.Davor;
                var faellig = davor.Faellig(auswertungen.Einstellungen().Dauerfrist);
                return new(id, titel, [zeile(davor.Name, auswertungen.Umsatzsteuer(davor).Zahllast, faellig >= heute), zeile($"{jetzt.Name}, bisher", auswertungen.Umsatzsteuer(jetzt).Zahllast)],
                    status.Voranmeldung != Voranmeldung.Keine && faellig >= heute ? $"Voranmeldung für {davor.Name} fällig am {Anzeige.Datum(faellig)}." : "", faellig >= heute && faellig <= heute.AddDays(5));
            default:
                if (!dienste.IstKleinunternehmer(heute)) return null;
                var grenze = auswertungen.Kleinunternehmergrenze(heute.Year);
                return new(id, titel, [zeile($"Umsatz {heute.Year}", grenze.Laufend, true), zeile("Grenze für nächstes Jahr", Kleinunternehmergrenze.GrenzeVorjahr), zeile("Grenze für dieses Jahr", Kleinunternehmergrenze.GrenzeLaufend)], SteuernSeite.Grenztext(grenze), grenze.Stufe != Grenzstufe.Ruhig);
        }
    }

    [RelayCommand] private void KachelnWaehlen() => Unterseite = new Kachelauswahl(auswertungen, Dialoge);

    [RelayCommand] private void Oeffnen(Aufgabe aufgabe) => Unterseite = aufgabe.Oeffnen();
    [RelayCommand] private void Neu(Buchungsart art) => Unterseite = dienste.Neu(art);
}

public sealed partial class Kachelschalter(string id, string name, bool sichtbar) : ObservableObject
{
    public string Id => id;
    public string Name => name;
    [ObservableProperty] private bool _sichtbar = sichtbar;
}

/// <summary>Kacheln ein- und ausblenden.</summary>
public sealed partial class Kachelauswahl : Unterseite
{
    public const string Konten = "konten", Jahr = "jahr", Rechnungen = "rechnungen", Umsatzsteuer = "umsatzsteuer", Grenze = "grenze";

    public static readonly Auswahl<string>[] Alle = [new(Konten, "Geldkonten"), new(Jahr, "Gewinn im laufenden Jahr"), new(Rechnungen, "Offene Rechnungen"), new(Umsatzsteuer, "Umsatzsteuer"), new(Grenze, "Kleinunternehmergrenze")];

    private readonly IAuswertungen _auswertungen;

    public Kachelauswahl(IAuswertungen auswertungen, IDialoge dialoge) : base(dialoge)
    {
        _auswertungen = auswertungen;
        var weg = auswertungen.Einstellungen().Ausgeblendet ?? [];
        Schalter = [.. Alle.Select(k => new Kachelschalter(k.Wert, k.Name, !weg.Contains(k.Wert)))];
    }

    public override string Titel => "Übersicht anpassen";
    public IReadOnlyList<Kachelschalter> Schalter { get; }

    [RelayCommand]
    private Task Speichern() => Ausfuehren(() =>
    {
        _auswertungen.Speichern(_auswertungen.Einstellungen() with { Ausgeblendet = [.. Schalter.Where(s => !s.Sichtbar).Select(s => s.Id)] });
        Schliessen();
    });
}
