using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnLedger.Application.Buchen;
using OwnLedger.Domain;
using OwnLedger.Domain.Buchen;
using OwnLedger.Presentation.Grundlage;
using OwnLedger.Presentation.Navigation;

namespace OwnLedger.Presentation.Buchen;

public enum Buchungszeitraum { DiesesJahr, LetztesJahr, DieserMonat, LetzterMonat, Alles }

public sealed partial class BuchungenSeite(Buchungsdienste dienste) : Seite(dienste.Dialoge)
{
    private bool _laedt;

    public override string Titel => "Buchungen";
    public override string Symbol => "M4 5h16v2H4z M4 9h10v2H4z M4 13h16v2H4z M4 17h10v2H4z";
    public override int Reihenfolge => 15;

    public Auswahl<Buchungszeitraum>[] Zeitraeume { get; } =
        [new(Buchungszeitraum.DiesesJahr, "Dieses Jahr"), new(Buchungszeitraum.LetztesJahr, "Letztes Jahr"), new(Buchungszeitraum.DieserMonat, "Dieser Monat"), new(Buchungszeitraum.LetzterMonat, "Letzter Monat"), new(Buchungszeitraum.Alles, "Alles")];

    public Auswahl<Buchungsart?>[] Arten { get; } = [new(null, "Alle Arten"), .. Enum.GetValues<Buchungsart>().Select(a => new Auswahl<Buchungsart?>(a, a.Name()))];

    [ObservableProperty] private string _suche = "";
    [ObservableProperty] private Auswahl<Buchungszeitraum>? _zeitraum;
    [ObservableProperty] private Auswahl<Buchungsart?>? _art;
    [ObservableProperty] private IReadOnlyList<Auswahl<long?>> _konten = [];
    [ObservableProperty] private Auswahl<long?>? _konto;
    [ObservableProperty] private bool _nurOffene;
    [ObservableProperty] private bool _nurOhneBeleg;
    [ObservableProperty] private IReadOnlyList<Buchungszeile> _zeilen = [];
    [ObservableProperty] private Buchungszeile? _gewaehlt;
    [ObservableProperty] private string _summe = "";
    [ObservableProperty] private bool _leer;

    public override void Laden()
    {
        _laedt = true;
        Zeitraum ??= Zeitraeume[0];
        Art ??= Arten[0];
        var konto = Konto?.Wert;
        Konten = [new(null, "Alle Konten"), .. dienste.Stammdaten.Geldkonten().Select(k => new Auswahl<long?>(k.Id, k.Name))];
        Konto = Konten.FirstOrDefault(k => k.Wert == konto) ?? Konten[0];
        _laedt = false;
        Suchen();
    }

    partial void OnSucheChanged(string value) => Suchen();
    partial void OnZeitraumChanged(Auswahl<Buchungszeitraum>? value) => Suchen();
    partial void OnArtChanged(Auswahl<Buchungsart?>? value) => Suchen();
    partial void OnKontoChanged(Auswahl<long?>? value) => Suchen();
    partial void OnNurOffeneChanged(bool value) => Suchen();
    partial void OnNurOhneBelegChanged(bool value) => Suchen();

    partial void OnGewaehltChanged(Buchungszeile? value)
    {
        if (value is null) return;
        Unterseite = dienste.Oeffnen(value.Id);
        Gewaehlt = null;
    }

    private void Suchen()
    {
        if (_laedt || Zeitraum is null) return;
        var (von, bis) = Grenzen(Zeitraum.Wert, dienste.Heute);
        Zeilen = dienste.Buchungen.Suchen(new(von, bis, Suche, Art?.Wert, Konto?.Wert, NurOffene: NurOffene, NurOhneBeleg: NurOhneBeleg));
        Leer = Zeilen.Count == 0;
        Geldbetrag summe(Buchungsart art) => new(Zeilen.Where(z => z.Art == art).Sum(z => z.Betrag.Cent));
        Summe = $"{Zeilen.Count} {(Zeilen.Count == 1 ? "Buchung" : "Buchungen")}, Einnahmen {Anzeige.Euro(summe(Buchungsart.Einnahme))}, Ausgaben {Anzeige.Euro(summe(Buchungsart.Ausgabe))}";
    }

    internal static (DateOnly? Von, DateOnly? Bis) Grenzen(Buchungszeitraum zeitraum, DateOnly heute)
    {
        var monat = new DateOnly(heute.Year, heute.Month, 1);
        return zeitraum switch
        {
            Buchungszeitraum.DiesesJahr => (new(heute.Year, 1, 1), new(heute.Year, 12, 31)),
            Buchungszeitraum.LetztesJahr => (new(heute.Year - 1, 1, 1), new(heute.Year - 1, 12, 31)),
            Buchungszeitraum.DieserMonat => (monat, monat.AddMonths(1).AddDays(-1)),
            Buchungszeitraum.LetzterMonat => (monat.AddMonths(-1), monat.AddDays(-1)),
            _ => (null, null),
        };
    }

    [RelayCommand]
    private Task Neu(Buchungsart art) => Ausfuehren(() =>
    {
        if (dienste.Stammdaten.Geldkonten().All(k => !k.Aktiv)) throw new Application.FachlicherFehler("Lege zuerst unter „Stammdaten“ ein Geldkonto an.");
        Unterseite = dienste.Neu(art);
    });

    [RelayCommand]
    private Task Festschreiben() => Ausfuehren(async () =>
    {
        var heute = dienste.Heute;
        var bis = new DateOnly(heute.Year, heute.Month, 1).AddDays(-1);
        if (!await Dialoge.Bestaetigen("Buchungen festschreiben?", $"Alle bezahlten Buchungen bis zum {Anzeige.Datum(bis)} lassen sich danach nicht mehr ändern, nur noch stornieren. Das ist sinnvoll, sobald du eine Voranmeldung abgegeben oder den Monat geprüft hast.", "Festschreiben")) return;
        var anzahl = dienste.Buchungen.Festschreiben(bis);
        Laden();
        Dialoge.Melden(anzahl == 1 ? "1 Buchung festgeschrieben." : $"{anzahl} Buchungen festgeschrieben.");
    });

    [RelayCommand]
    private void Wiederholungen() => Unterseite = new WiederholungenSeite(dienste);
}
