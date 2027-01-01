using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnLedger.Application;
using OwnLedger.Application.Rechnungen;
using OwnLedger.Domain.Rechnungen;
using OwnLedger.Domain.Steuern;
using OwnLedger.Presentation.Buchen;
using OwnLedger.Presentation.Grundlage;
using OwnLedger.Presentation.Navigation;

namespace OwnLedger.Presentation.Rechnungen;

public sealed record Rechnungsdienste(IRechnungen Rechnungen, IAngebote Angebote, IMahnungen Mahnungen, Buchungsdienste Buchen)
{
    /// <summary>Seiten eines PDFs als Bilder, leer, wenn das Gerät keine zeigen kann.</summary>
    public async Task<IReadOnlyList<Bitmap>> Seitenbilder(Func<byte[]> pdf)
    {
        try { return await Buchen.Geraet.PdfAnzeigen(await Task.Run(pdf), 20) is { } seiten ? await BelegAnsehen.Seitenbilder(seiten) : []; }
        catch (Exception) { Buchen.Dialoge.Melden("Die Vorschau ist fehlgeschlagen. Das PDF lässt sich trotzdem speichern.", fehler: true); return []; }
    }


    public Rechnung Leer()
    {
        var e = Rechnungen.Einstellungen();
        var fall = Buchen.IstKleinunternehmer(Buchen.Heute) ? Steuerfall.Kleinunternehmer : Steuerfall.Steuerpflichtig;
        var kategorie = Buchen.Stammdaten.Kategorien().FirstOrDefault(k => k is { Richtung: Domain.Stammdaten.Buchungsrichtung.Einnahme, Aktiv: true })?.Id;
        return new(0, Buchen.Heute, Buchen.Heute, null, e.Zahlungsziel, fall, [new("", 1, Einheit.Stueck, 0, 19, kategorie)], null, e.Einleitung, e.Schlusstext);
    }
}

public sealed record Rechnungszeile(Rechnungsstand Stand, DateOnly Heute)
{
    private Rechnung R => Stand.Rechnung;
    private Rechnungsstatus Zustand => Stand.Status(Heute);
    public string Titel => Stand.Kunde.Length > 0 ? Stand.Kunde : "Ohne Kunde";
    public string Zusatz => $"{(R.IstStorno ? "Storno " : "")}{R.Nummer ?? "Entwurf"}  {Anzeige.Datum(R.Datum)}" + (Zustand is Rechnungsstatus.Offen or Rechnungsstatus.Teilbezahlt or Rechnungsstatus.Ueberfaellig ? "  fällig " + Anzeige.Datum(R.Faellig) : "");
    public string Betrag => Anzeige.Euro(R.Brutto);
    public string Status => R.IstStorno ? "Stornorechnung" : Zustand.Name();
    public bool Dringend => Zustand == Rechnungsstatus.Ueberfaellig;

    /// <summary>Diesen Text liest die Vorlesefunktion des Geräts.</summary>
    public override string ToString() => Anzeige.Vorlesen(Titel, Zusatz, Betrag, Status);
}

public sealed partial class RechnungenSeite(Rechnungsdienste dienste) : Seite(dienste.Buchen.Dialoge)
{
    public override string Titel => "Rechnungen";
    public override string Symbol => "M5 2h14v20l-3.500-2-3.500 2-3.500-2L5 22z M8 7v1.500h8V7z M8 11v1.500h8V11z M8 15v1.500h5V15z";
    public override int Reihenfolge => 10;

    [ObservableProperty] private string _suche = "";
    [ObservableProperty] private bool _nurOffene;
    [ObservableProperty] private IReadOnlyList<Rechnungszeile> _zeilen = [];
    [ObservableProperty] private Rechnungszeile? _gewaehlt;
    [ObservableProperty] private bool _leer;
    [ObservableProperty] private string _summe = "";

    public override void Laden()
    {
        var heute = dienste.Buchen.Heute;
        Zeilen = [.. dienste.Rechnungen.Alle()
            .Where(r => (!NurOffene || r.Offen.Cent != 0) && $"{r.Kunde} {r.Rechnung.Nummer} {Anzeige.Euro(r.Rechnung.Brutto)} {string.Join(' ', r.Rechnung.Posten.Select(p => p.Text))}".Contains(Suche.Trim(), StringComparison.CurrentCultureIgnoreCase))
            .Select(r => new Rechnungszeile(r, heute))];
        Leer = Zeilen.Count == 0;
        Summe = "Offen " + Anzeige.Euro(new(Zeilen.Sum(z => z.Stand.Offen.Cent)));
    }

    partial void OnSucheChanged(string value) => Laden();
    partial void OnNurOffeneChanged(bool value) => Laden();

    partial void OnGewaehltChanged(Rechnungszeile? value)
    {
        if (value is null) return;
        Unterseite = value.Stand.Rechnung.Fest ? new RechnungAnsehen(dienste, value.Stand.Rechnung.Id) : new RechnungBearbeiten(dienste, value.Stand.Rechnung);
        Gewaehlt = null;
    }

    [RelayCommand] private void Neu() => Unterseite = new RechnungBearbeiten(dienste, dienste.Leer());
    [RelayCommand] private void Angebote() => Unterseite = new Angebotsliste(dienste);
}

public sealed partial class RechnungseinstellungenBearbeiten : Unterseite
{
    private readonly Rechnungsdienste _d;
    private readonly int _nummer;

    [ObservableProperty] private string _zahlungsziel;
    [ObservableProperty] private string _praefix;
    [ObservableProperty] private string _letzteNummer;
    [ObservableProperty] private string _einleitung;
    [ObservableProperty] private string _schlusstext;

    public RechnungseinstellungenBearbeiten(Rechnungsdienste dienste) : base(dienste.Buchen.Dialoge)
    {
        _d = dienste;
        var e = dienste.Rechnungen.Einstellungen();
        _nummer = dienste.Rechnungen.LetzteNummer(Jahr);
        (_zahlungsziel, _praefix, _letzteNummer, _einleitung, _schlusstext) = (e.Zahlungsziel.ToString(Anzeige.Deutsch), e.Praefix, _nummer.ToString(Anzeige.Deutsch), e.Einleitung, e.Schlusstext);
    }

    public override string Titel => "Rechnungen einrichten";
    public int Jahr => _d.Buchen.Heute.Year;
    public string Nummernfeld => $"Letzte vergebene Nummer {Jahr} auf diesem Gerät";

    [RelayCommand]
    private Task Speichern() => Ausfuehren(() =>
    {
        if (!int.TryParse(Zahlungsziel, out var ziel)) throw new FachlicherFehler("Bitte gib das Zahlungsziel in Tagen ein.");
        if (!int.TryParse(LetzteNummer, out var nummer)) throw new FachlicherFehler("Bitte gib die letzte Nummer als Zahl ein.");
        if (nummer != _nummer) _d.Rechnungen.LetzteNummerSetzen(Jahr, nummer);
        _d.Rechnungen.Speichern(new Rechnungseinstellungen(ziel, Praefix, Einleitung, Schlusstext));
        Schliessen();
    });
}
