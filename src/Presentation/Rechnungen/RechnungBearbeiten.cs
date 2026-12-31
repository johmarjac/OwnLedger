using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnLedger.Application;
using OwnLedger.Domain;
using OwnLedger.Domain.Rechnungen;
using OwnLedger.Domain.Stammdaten;
using OwnLedger.Domain.Steuern;
using OwnLedger.Presentation.Grundlage;
using OwnLedger.Presentation.Navigation;
using OwnLedger.Presentation.Stammdaten;

namespace OwnLedger.Presentation.Rechnungen;

public sealed partial class PostenModell : ObservableObject
{
    private readonly bool _bereit;

    [ObservableProperty] private string _text;
    [ObservableProperty] private string _menge;
    [ObservableProperty] private Auswahl<Einheit> _einheit;
    [ObservableProperty] private string _preis;
    [ObservableProperty] private string _satz;
    [ObservableProperty] private string _rabatt;
    [ObservableProperty] private Kategorie? _kategorie;
    [ObservableProperty] private string _summe = "";

    public PostenModell(RechnungBearbeiten eltern, Rechnungsposten p)
    {
        Eltern = eltern;
        (_text, _menge, _preis) = (p.Text, p.Menge.ToString("0.####", Anzeige.Deutsch), p.Einzelpreis == 0 ? "" : p.Einzelpreis.ToString("0.00##", Anzeige.Deutsch));
        (_satz, _rabatt) = (Anzeige.Prozent(p.Satz), p.RabattProzent == 0 ? "" : Anzeige.Prozent(p.RabattProzent));
        _einheit = eltern.Einheiten.First(e => e.Wert == p.Einheit);
        _kategorie = eltern.Kategorien.FirstOrDefault(k => k.Id == p.KategorieId);
        _bereit = true;
        Rechnen();
    }

    public RechnungBearbeiten Eltern { get; }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (!_bereit || e.PropertyName == nameof(Summe)) return;
        Rechnen();
        Eltern.PostenGeaendert();
    }

    private void Rechnen() => Summe = Versuchen() is { } p ? Anzeige.Euro(p.Netto) : "";

    /// <summary>Unvollständige Eingaben zählen beim Tippen als null.</summary>
    public Rechnungsposten? Versuchen()
    {
        try { return Lesen(); }
        catch (Exception e) when (e is FachlicherFehler or OverflowException) { return null; }
    }

    public Rechnungsposten Lesen()
    {
        static decimal zahl(string text, string feld, bool leerErlaubt = false) =>
            leerErlaubt && string.IsNullOrWhiteSpace(text) ? 0 : PreisLesen(text) ?? throw new FachlicherFehler($"Bitte prüfe die Eingabe bei „{feld}“.");
        return new(Text.Trim(), zahl(Menge, "Menge"), Einheit.Wert, zahl(Preis, "Einzelpreis", true), zahl(Satz, "Umsatzsteuer", true), Kategorie?.Id, zahl(Rabatt, "Rabatt", true));
    }

    /// <summary>Wie Beträge, aber mit bis zu vier Nachkommastellen.</summary>
    internal static decimal? PreisLesen(string text) =>
        Anzeige.BetragLesen(text) is { } b ? b.Euro : !text.Contains('.') && Anzeige.ZahlLesen(text.Replace("€", "")) is { } z && Math.Abs(z) < 1_000_000_000m && decimal.Round(z, 4) == z ? z : null;
}

/// <summary>Formular für einen Rechnungsentwurf.</summary>
public sealed partial class RechnungBearbeiten : Unterseite
{
    private readonly Rechnungsdienste _d;
    private Rechnung _original;
    private bool _geaendert;

    [ObservableProperty] private IReadOnlyList<Kontakt> _kunden = [];
    [ObservableProperty] private Kontakt? _kunde;
    [ObservableProperty] private DateTime? _datum;
    [ObservableProperty] private DateTime? _leistungVon;
    [ObservableProperty] private DateTime? _leistungBis;
    [ObservableProperty] private DateTime? _gueltigBis;
    [ObservableProperty] private string _zahlungsziel;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(MitSteuer)), NotifyPropertyChangedFor(nameof(MitHinweis))] private Auswahl<Steuerfall> _steuerfall;
    [ObservableProperty] private string _steuerhinweis;
    [ObservableProperty] private string _kaeuferreferenz;
    [ObservableProperty] private string _einleitung;
    [ObservableProperty] private string _schlusstext;
    [ObservableProperty] private Auswahl<long?> _bereich;
    [ObservableProperty] private string _summe = "";

    public RechnungBearbeiten(Rechnungsdienste dienste, Rechnung r) : base(dienste.Buchen.Dialoge)
    {
        (_d, _original) = (dienste, r);
        Kategorien = [.. dienste.Buchen.Stammdaten.Kategorien().Where(k => k.Richtung == Buchungsrichtung.Einnahme && (k.Aktiv || r.Posten.Any(p => p.KategorieId == k.Id)))];
        Bereiche = [new(null, "Kein Bereich"), .. dienste.Buchen.Stammdaten.Bereiche().Where(b => b.Aktiv || b.Id == r.BereichId).Select(b => new Auswahl<long?>(b.Id, b.Name))];
        Steuerfaelle = [.. Enum.GetValues<Steuerfall>().Where(f => f.ErlaubtBeiEinnahme()).Select(f => new Auswahl<Steuerfall>(f, f.Name(true)))];
        KundenLaden(r.KundeId);
        (_datum, _leistungVon, _leistungBis) = (Anzeige.AlsZeit(r.Datum), Anzeige.AlsZeit(r.LeistungVon), Anzeige.AlsZeit(r.LeistungBis));
        _gueltigBis = Anzeige.AlsZeit(r.GueltigBis);
        (_zahlungsziel, _steuerhinweis, _kaeuferreferenz, _einleitung, _schlusstext) = (r.Zahlungsziel.ToString(Anzeige.Deutsch), r.Steuerhinweis, r.Kaeuferreferenz, r.Einleitung, r.Schlusstext);
        _steuerfall = Steuerfaelle.First(f => f.Wert == r.Steuerfall);
        _bereich = Bereiche.FirstOrDefault(b => b.Wert == r.BereichId) ?? Bereiche[0];
        Posten = [.. r.Posten.Select(p => new PostenModell(this, p))];
        Posten.CollectionChanged += (_, _) => PostenGeaendert();
        SummeZeigen();
        _geaendert = false;
    }

    public override string Titel => (_original.Id == 0, IstAngebot) switch { (true, true) => "Neues Angebot", (true, false) => "Neue Rechnung", (false, true) => "Angebotsentwurf", _ => "Rechnungsentwurf" };
    public bool IstAngebot => _original.IstAngebot;
    public string Datumsfeld => IstAngebot ? "Datum" : "Rechnungsdatum";
    public override bool Ungespeichert => _geaendert;
    public bool KannLoeschen => _original.Id != 0;
    public bool MitSteuer => Steuerfall.Wert == Domain.Steuern.Steuerfall.Steuerpflichtig;
    public bool MitHinweis => Steuerfall.Wert is Domain.Steuern.Steuerfall.Steuerfrei or Domain.Steuern.Steuerfall.LeistungAusland or Domain.Steuern.Steuerfall.Ohne;
    public IReadOnlyList<Kategorie> Kategorien { get; }
    public IReadOnlyList<Auswahl<long?>> Bereiche { get; }
    public bool HatBereiche => Bereiche.Count > 1;
    public IReadOnlyList<Auswahl<Steuerfall>> Steuerfaelle { get; }
    public Auswahl<Einheit>[] Einheiten { get; } = [.. Enum.GetValues<Einheit>().Select(e => new Auswahl<Einheit>(e, e.Name()))];
    public ObservableCollection<PostenModell> Posten { get; }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(Kunde) or nameof(Datum) or nameof(LeistungVon) or nameof(LeistungBis) or nameof(GueltigBis) or nameof(Zahlungsziel) or nameof(Steuerfall) or nameof(Steuerhinweis) or nameof(Kaeuferreferenz) or nameof(Einleitung) or nameof(Schlusstext) or nameof(Bereich)) _geaendert = true;
        if (e.PropertyName == nameof(Steuerfall)) SummeZeigen();
    }

    internal void PostenGeaendert()
    {
        _geaendert = true;
        SummeZeigen();
    }

    private void SummeZeigen()
    {
        if (Posten is null) return;
        var r = _original with { Steuerfall = Steuerfall.Wert, Posten = [.. Posten.Select(p => p.Versuchen()).OfType<Rechnungsposten>()] };
        Summe = MitSteuer ? $"Netto {Anzeige.Euro(r.Netto)}, Umsatzsteuer {Anzeige.Euro(r.Steuer)}, gesamt {Anzeige.Euro(r.Brutto)}" : $"Gesamt {Anzeige.Euro(r.Brutto)}";
    }

    private void KundenLaden(long? id)
    {
        Kunden = [.. _d.Buchen.Stammdaten.Kontakte().Where(k => (k.IstKunde && k.Aktiv) || k.Id == id)];
        Kunde = Kunden.FirstOrDefault(k => k.Id == id);
    }

    private Rechnung Lesen() => _original with
    {
        KundeId = Kunde?.Id,
        Datum = Anzeige.AlsTag(Datum) ?? throw new FachlicherFehler("Bitte gib das Rechnungsdatum ein."),
        LeistungVon = Anzeige.AlsTag(IstAngebot ? Datum : LeistungVon) ?? throw new FachlicherFehler("Bitte gib an, wann du die Leistung erbracht hast."),
        LeistungBis = IstAngebot ? null : Anzeige.AlsTag(LeistungBis),
        GueltigBis = !IstAngebot ? null : Anzeige.AlsTag(GueltigBis) ?? throw new FachlicherFehler("Bitte gib an, bis wann das Angebot gilt."),
        Zahlungsziel = int.TryParse(Zahlungsziel, out var tage) ? tage : throw new FachlicherFehler("Bitte gib das Zahlungsziel in Tagen ein."),
        Steuerfall = Steuerfall.Wert,
        Steuerhinweis = MitHinweis ? Steuerhinweis.Trim() : "",
        Kaeuferreferenz = Kaeuferreferenz.Trim(),
        Einleitung = Einleitung,
        Schlusstext = Schlusstext,
        BereichId = Bereich.Wert,
        Posten = [.. Posten.Select(p => p.Lesen())],
    };

    private long Sichern()
    {
        var r = Lesen();
        _original = r with { Id = IstAngebot ? _d.Angebote.Speichern(r) : _d.Rechnungen.Speichern(r) };
        _geaendert = false;
        OnPropertyChanged(nameof(KannLoeschen));
        return _original.Id;
    }

    [RelayCommand] private void PostenHinzufuegen() => Posten.Add(new(this, new("", 1, Posten.LastOrDefault()?.Einheit.Wert ?? Einheit.Stueck, 0, Posten.LastOrDefault()?.Versuchen()?.Satz ?? 19, (Posten.LastOrDefault()?.Kategorie ?? Kategorien.FirstOrDefault())?.Id)));
    [RelayCommand] private void PostenEntfernen(PostenModell posten) => Posten.Remove(posten);

    [RelayCommand]
    private void KundeBearbeiten() => Wechseln(new KontaktBearbeiten(_d.Buchen, Kunde ?? new Kontakt(0, "", true, false)) { Vorher = this, Gespeichert = id => KundenLaden(id) });

    [RelayCommand] private Task Speichern() => Ausfuehren(() => { Sichern(); Schliessen(); Dialoge.Melden("Entwurf gespeichert."); });

    [RelayCommand]
    private Task Vorschau() => Ausfuehren(async () =>
    {
        var pdf = _d.Rechnungen.Vorschau(Lesen());
        if (await _d.Buchen.Geraet.PdfAnzeigen(pdf, 20) is { } seiten) Wechseln(new Dokumentvorschau(Dialoge, "Vorschau", await Buchen.BelegAnsehen.Seitenbilder(seiten)) { Vorher = this });
        else await _d.Buchen.Fenster.DateiSpeichern("Vorschau speichern", "Entwurf.pdf", async ziel => await ziel.WriteAsync(pdf));
    });

    [RelayCommand]
    private Task Festschreiben() => Ausfuehren(async () =>
    {
        if (IstAngebot)
        {
            if (!await Dialoge.Bestaetigen("Angebot ausstellen?", "Es bekommt jetzt seine Nummer und lässt sich danach nicht mehr ändern. Für eine neue Fassung nutzt du es als Vorlage.", "Ausstellen")) return;
            var angebot = Sichern();
            _d.Angebote.Ausstellen(angebot);
            Wechseln(new AngebotAnsehen(_d, angebot) { Vorher = Vorher });
            return;
        }
        if (!await Dialoge.Bestaetigen("Rechnung ausstellen?", "Sie bekommt jetzt ihre Nummer und lässt sich danach nicht mehr ändern, nur noch stornieren. Sieh dir vorher die Vorschau an.", "Ausstellen")) return;
        var id = Sichern();
        _d.Rechnungen.Festschreiben(id);
        Wechseln(new RechnungAnsehen(_d, id));
    });

    [RelayCommand]
    private Task Loeschen() => Ausfuehren(async () =>
    {
        if (!await Dialoge.Bestaetigen("Entwurf löschen?", "Er hat noch keine Nummer, es entsteht also keine Lücke.", "Löschen")) return;
        if (IstAngebot) _d.Angebote.Loeschen(_original.Id);
        else _d.Rechnungen.Loeschen(_original.Id);
        _geaendert = false;
        Schliessen();
    });
}

public sealed class Dokumentvorschau(IDialoge dialoge, string titel, IReadOnlyList<Avalonia.Media.Imaging.Bitmap> bilder) : Unterseite(dialoge)
{
    public override string Titel => titel;
    public IReadOnlyList<Avalonia.Media.Imaging.Bitmap> Bilder => bilder;
}
