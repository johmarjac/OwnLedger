using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnLedger.Application;
using OwnLedger.Application.Bank;
using OwnLedger.Domain;
using OwnLedger.Domain.Buchen;
using OwnLedger.Domain.Stammdaten;
using OwnLedger.Domain.Steuern;
using OwnLedger.Presentation.Buchen;
using OwnLedger.Presentation.Grundlage;
using OwnLedger.Presentation.Navigation;
using OwnLedger.Presentation.Rechnungen;

namespace OwnLedger.Presentation.Bank;

public sealed record Umsatzzeile(Bankumsatz Umsatz, string Konto)
{
    public string Partner => Umsatz.Umsatz.Partner.Length > 0 ? Umsatz.Umsatz.Partner : Umsatz.Umsatz.Zweck.Length > 0 ? Umsatz.Umsatz.Zweck : "Ohne Angabe";
    /// <summary>Leer, wenn er schon als Partner dasteht. Revolut etwa hat für beides nur eine Spalte.</summary>
    public string Zweck => Umsatz.Umsatz.Zweck == Partner ? "" : Umsatz.Umsatz.Zweck;
    public string Betrag => Anzeige.Euro(Umsatz.Umsatz.Betrag);
    public string Tag => $"{Anzeige.Datum(Umsatz.Umsatz.Tag)}  {Konto}";
    public bool HatVorschlag => Umsatz.Vorschlag is not null;
    public string Vorschlag => Umsatz.Vorschlag?.Text ?? "";
}

public sealed partial class BankSeite(IBankimport bank, Buchungsdienste buchen, Rechnungsdienste rechnungen) : Seite(buchen.Dialoge)
{
    public override string Titel => "Bank";
    public override string Symbol => "M2 5h20v14H2z M4 9v8h16V9z M4 7h16v.500H4z M6 13h6v2H6z";
    public override int Reihenfolge => 25;

    [ObservableProperty] private UmsaetzeZuordnen? _umsaetze;

    public override void Laden()
    {
        // Dieselbe Liste wie von der Übersicht aus, nur eingebettet. Formulare öffnen als Unterseite dieser Seite.
        Umsaetze ??= new(bank, rechnungen) { BeimWechseln = ziel => Unterseite = ziel, IstEingebettet = true };
        Umsaetze.Angezeigt();
    }

    [RelayCommand]
    private Task Einlesen() => Ausfuehren(async () =>
    {
        var konten = Konten();
        if ((await buchen.Fenster.DateienOeffnen("Kontoumsätze öffnen", false, "csv", "xlsx", "pdf", "txt", "xml", "zip")).FirstOrDefault() is { } datei) Oeffnen(konten, datei);
    });

    /// <summary>Für Dateien, die eine andere App an OwnLedger übergibt.</summary>
    public Task Einlesen(GewaehlteDatei datei) => Ausfuehren(() => Oeffnen(Konten(), datei));

    /// <summary>Ob in der Datei Umsätze zu erkennen sind.</summary>
    public bool IstAuszug(GewaehlteDatei datei)
    {
        try { return bank.Lesen(datei.Inhalt).Zeilen.Count > 0; }
        catch (FachlicherFehler) { return false; }
    }

    private List<Geldkonto> Konten()
    {
        var konten = buchen.Stammdaten.Geldkonten().Where(k => k.Aktiv).ToList();
        if (konten.Count == 0) throw new FachlicherFehler("Lege zuerst in den Stammdaten ein Geldkonto an.");
        return konten;
    }

    private void Oeffnen(List<Geldkonto> konten, GewaehlteDatei datei) => Unterseite = new CsvEinlesen(bank, konten, bank.Lesen(datei.Inhalt), Dialoge);

    [RelayCommand]
    private Task Zurueckholen() => Ausfuehren(() =>
    {
        var anzahl = bank.IgnorierteZurueckholen();
        Dialoge.Melden(anzahl == 0 ? "Es sind keine Umsätze ausgeblendet." : anzahl == 1 ? "1 Umsatz ist wieder da." : $"{anzahl} Umsätze sind wieder da.");
        Laden();
    });
}

/// <summary>Noch nicht gebuchte Kontoumsätze mit Vorschlägen.</summary>
public sealed partial class UmsaetzeZuordnen(IBankimport bank, Rechnungsdienste rechnungen) : Unterseite(rechnungen.Buchen.Dialoge)
{
    [ObservableProperty] private IReadOnlyList<Umsatzzeile> _zeilen = [];
    [ObservableProperty] private bool _leer;
    [ObservableProperty] private string? _alleText;

    private Buchungsdienste Buchen => rechnungen.Buchen;
    public bool IstEingebettet { get; init; }
    public override string Titel => "Kontoumsätze";

    public override void Angezeigt()
    {
        var konten = Buchen.Stammdaten.Geldkonten().ToDictionary(k => k.Id, k => k.Name);
        Zeilen = [.. bank.Offene().Select(u => new Umsatzzeile(u, konten[u.GeldkontoId]))];
        Leer = Zeilen.Count == 0;
        var anzahl = Zeilen.Count(z => z.HatVorschlag);
        AlleText = anzahl > 1 ? $"Alle {anzahl} Vorschläge übernehmen" : null;
    }

    [RelayCommand]
    private Task Uebernehmen(Umsatzzeile zeile) => Ausfuehren(() => { bank.Uebernehmen(zeile.Umsatz); Angezeigt(); });

    [RelayCommand]
    private Task AlleUebernehmen() => Ausfuehren(async () =>
    {
        var alle = Zeilen.Where(z => z.HatVorschlag).ToList();
        if (!await Dialoge.Bestaetigen($"{alle.Count} Vorschläge übernehmen?", "Sieh die Liste vorher durch. Falsche Zuordnungen kannst du später nur einzeln zurücknehmen.", "Übernehmen")) return;
        try { foreach (var z in alle) bank.Uebernehmen(z.Umsatz); }
        finally { Angezeigt(); }
        Dialoge.Melden(alle.Count == 1 ? "1 Umsatz gebucht." : $"{alle.Count} Umsätze gebucht.");
    });

    [RelayCommand]
    private Task Buchung(Umsatzzeile zeile) => Ausfuehren(async () =>
    {
        var u = zeile.Umsatz;
        var betrag = u.Umsatz.Betrag;
        var eingang = betrag.Cent > 0;
        var andere = Buchen.Stammdaten.Geldkonten().Where(k => k.Aktiv && k.Id != u.GeldkontoId).ToList();
        var offene = rechnungen.Rechnungen.Alle().Where(r => Math.Sign(r.Offen.Cent) == Math.Sign(betrag.Cent) && Math.Abs(r.Offen.Cent) >= Math.Abs(betrag.Cent)).OrderBy(r => r.Rechnung.Datum).Take(12).ToList();

        var wege = new List<(string Name, Func<Task> Weg)> { (eingang ? "Einnahme" : "Ausgabe", () => Formular(u, eingang ? Buchungsart.Einnahme : Buchungsart.Ausgabe)) };
        if (offene.Count > 0) wege.Add((eingang ? "Zahlung einer Rechnung" : "Rückzahlung zu einer Rechnung", async () =>
        {
            if (await Dialoge.Waehlen("Welche Rechnung?", $"{zeile.Partner}, {zeile.Betrag}", [.. offene.Select(r => $"{r.Rechnung.Nummer}  {r.Kunde}  offen {Anzeige.Euro(r.Offen)}")]) is not { } nr) return;
            bank.AlsZahlung(u, offene[nr].Rechnung.Id);
            Angezeigt();
        }));
        wege.Add((eingang ? "Privateinlage" : "Privatentnahme", () => Formular(u, eingang ? Buchungsart.Privateinlage : Buchungsart.Privatentnahme)));
        wege.Add((eingang ? "Erstattung einer Ausgabe" : "Erstattung einer Einnahme", () => Formular(u, eingang ? Buchungsart.Ausgabe : Buchungsart.Einnahme)));
        if (andere.Count > 0) wege.Add(("Umbuchung zwischen eigenen Konten", () => Formular(u, Buchungsart.Umbuchung, andere[0].Id)));
        if (await Dialoge.Waehlen("Was war das?", $"{zeile.Partner}, {zeile.Betrag}", [.. wege.Select(w => w.Name)]) is { } wahl) await wege[wahl].Weg();
    });

    private Task Formular(Bankumsatz u, Buchungsart art, long? anderes = null)
    {
        var (tag, betrag, partner, _, zweck) = u.Umsatz;
        var eingang = betrag.Cent > 0;
        // Eine Erstattung ist eine Buchung der anderen Art mit negativem Betrag.
        var wert = new Geldbetrag((art == Buchungsart.Ausgabe && eingang) || (art == Buchungsart.Einnahme && !eingang) ? -Math.Abs(betrag.Cent) : Math.Abs(betrag.Cent));
        var klein = Buchen.IstKleinunternehmer(tag);
        var fall = art switch
        {
            Buchungsart.Einnahme => klein ? Steuerfall.Kleinunternehmer : Steuerfall.Steuerpflichtig,
            Buchungsart.Ausgabe when !klein => Steuerfall.Steuerpflichtig,
            _ => Steuerfall.Ohne,
        };
        var satz = fall == Steuerfall.Steuerpflichtig ? 19 : 0;
        var (von, nach) = art != Buchungsart.Umbuchung ? (u.GeldkontoId, (long?)null) : eingang ? (anderes!.Value, u.GeldkontoId) : (u.GeldkontoId, anderes);
        var text = zweck.Length > 0 ? zweck : partner;
        var form = new BuchungBearbeiten(Buchen, new Buchung(0, art, tag, text.Length > 200 ? text[..200] : text, [new(null, null, wert, fall, satz, Steuerrechnung.Fuer(fall, wert, satz))], von, nach), [])
        {
            Vorher = IstEingebettet ? null : this,
            Gespeichert = id => bank.Zuordnen(u.Id, id),
        };
        if (art is Buchungsart.Einnahme or Buchungsart.Ausgabe) form.Kontakt = partner;
        Wechseln(form);
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task Ausblenden(Umsatzzeile zeile) => Ausfuehren(() => { bank.Ignorieren(zeile.Umsatz.Id); Angezeigt(); });
}

/// <summary>Spalten einer CSV-Datei prüfen und einlesen.</summary>
public sealed partial class CsvEinlesen : Unterseite
{
    private readonly IBankimport _bank;
    private readonly CsvTabelle _tabelle;

    [ObservableProperty] private Auswahl<long> _konto;
    [ObservableProperty] private Auswahl<int?> _tag;
    [ObservableProperty] private Auswahl<int?> _betrag;
    [ObservableProperty] private Auswahl<int?> _kennzeichen;
    [ObservableProperty] private Auswahl<int?> _ausgang;
    [ObservableProperty] private Auswahl<int?> _eingang;
    [ObservableProperty] private Auswahl<int?> _partner;
    [ObservableProperty] private Auswahl<int?> _iban;
    [ObservableProperty] private Auswahl<int?> _zweck;
    [ObservableProperty] private Auswahl<int?> _gebuehr;
    private readonly Spaltenzuordnung _geraten;
    [ObservableProperty] private IReadOnlyList<Umsatzzeile> _beispiele = [];
    [ObservableProperty] private string _zusammenfassung = "";
    [ObservableProperty] private bool _lesbar;

    public CsvEinlesen(IBankimport bank, IReadOnlyList<Geldkonto> konten, CsvTabelle tabelle, IDialoge dialoge) : base(dialoge)
    {
        (_bank, _tabelle) = (bank, tabelle);
        Konten = [.. konten.Select(k => new Auswahl<long>(k.Id, k.Name))];
        _konto = Konten[0];
        Spalten = [new(null, "Nicht vorhanden"), .. tabelle.Spalten.Select((s, i) => new Auswahl<int?>(i, s.Length > 0 ? s : $"Spalte {i + 1}"))];
        Auswahl<int?> spalte(int? nr) => Spalten.FirstOrDefault(s => s.Wert == nr) ?? Spalten[0];
        var z = _geraten = bank.Zuordnung(tabelle);
        (_tag, _betrag, _kennzeichen, _ausgang, _eingang, _partner, _iban, _zweck, _gebuehr) = (spalte(z.Tag), spalte(z.Betrag), spalte(z.Kennzeichen), spalte(z.Ausgang), spalte(z.Eingang), spalte(z.Partner), spalte(z.Iban), spalte(z.Zweck), spalte(z.Gebuehr));
        Vorschau();
    }

    public override string Titel => "Umsätze einlesen";
    public IReadOnlyList<Auswahl<long>> Konten { get; }
    public IReadOnlyList<Auswahl<int?>> Spalten { get; }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(Tag) or nameof(Betrag) or nameof(Kennzeichen) or nameof(Ausgang) or nameof(Eingang) or nameof(Partner) or nameof(Iban) or nameof(Zweck) or nameof(Gebuehr)) Vorschau();
    }

    private Spaltenzuordnung Zuordnung() => new(Tag?.Wert, Betrag?.Wert, Kennzeichen?.Wert, Ausgang?.Wert, Eingang?.Wert, Partner?.Wert, Iban?.Wert, Zweck?.Wert, Gebuehr?.Wert, _geraten.Waehrung, _geraten.Status);

    private void Vorschau()
    {
        try
        {
            var alle = _bank.Umwandeln(_tabelle, Zuordnung());
            Lesbar = alle.Count > 0;
            Beispiele = [.. alle.Take(3).Select(u => new Umsatzzeile(new(0, 0, u, null), ""))];
            Zusammenfassung = alle.Count == 0 ? "Mit dieser Zuordnung sind keine Umsätze zu erkennen." :
                $"{alle.Count} Umsätze vom {Anzeige.Datum(alle.Min(u => u.Tag))} bis {Anzeige.Datum(alle.Max(u => u.Tag))}. Eingänge {Anzeige.Euro(new(alle.Where(u => u.Betrag.Cent > 0).Sum(u => u.Betrag.Cent)))}, Ausgänge {Anzeige.Euro(new(alle.Where(u => u.Betrag.Cent < 0).Sum(u => u.Betrag.Cent)))}.";
            if (_bank.Uebersprungen(_tabelle, Zuordnung()) is > 0 and var n) Zusammenfassung += $" {n} {(n == 1 ? "Zeile zählt" : "Zeilen zählen")} nicht, weil sie in fremder Währung oder nicht ausgeführt {(n == 1 ? "ist" : "sind")}.";
            if (_tabelle.Hinweis.Length > 0) Zusammenfassung += " " + _tabelle.Hinweis;
        }
        catch (FachlicherFehler e) { (Lesbar, Beispiele, Zusammenfassung) = (false, [], e.Message); }
    }

    [RelayCommand]
    private Task Einlesen() => Ausfuehren(() =>
    {
        var e = _bank.Einlesen(Konto.Wert, _tabelle, Zuordnung());
        Schliessen();
        Dialoge.Melden($"{e.Neu} neue Umsätze eingelesen." + (e.Bekannt > 0 ? $" {e.Bekannt} waren schon da." : "") + (e.VorAnfangsbestand > 0 ? $" {e.VorAnfangsbestand} liegen vor dem Anfangsbestand des Kontos und fehlen deshalb." : ""));
    });
}
