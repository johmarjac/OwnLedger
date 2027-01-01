using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnLedger.Application;
using OwnLedger.Application.Buchen;
using OwnLedger.Domain;
using OwnLedger.Domain.Buchen;
using OwnLedger.Domain.Stammdaten;
using OwnLedger.Domain.Steuern;
using OwnLedger.Presentation.Grundlage;
using OwnLedger.Presentation.Navigation;

namespace OwnLedger.Presentation.Buchen;

/// <summary>Eine Zeile mit Kategorie, Betrag und Steuer.</summary>
public sealed partial class PositionModell : ObservableObject
{
    private readonly BuchungBearbeiten _eltern;
    private bool _still = true;

    [ObservableProperty] private Kategorie? _kategorie;
    [ObservableProperty] private Auswahl<long?>? _bereich;
    [ObservableProperty] private string _betrag;
    [ObservableProperty] private Auswahl<Steuerfall>? _steuerfall;
    [ObservableProperty] private string _satz;
    [ObservableProperty] private string _steuer;
    [ObservableProperty] private string _privat;
    [ObservableProperty] private bool _mitSatz;

    public PositionModell(BuchungBearbeiten eltern, Position p)
    {
        _eltern = eltern;
        _kategorie = eltern.Kategorien.FirstOrDefault(k => k.Id == p.KategorieId);
        _bereich = eltern.Bereiche.FirstOrDefault(b => b.Wert == p.BereichId) ?? eltern.Bereiche[0];
        _betrag = p.Betrag == Geldbetrag.Null ? "" : Anzeige.Eingabe(p.Betrag);
        _steuerfall = eltern.Steuerfaelle.FirstOrDefault(f => f.Wert == p.Steuerfall);
        _satz = Anzeige.Prozent(p.Satz);
        _steuer = Anzeige.Eingabe(p.Steuer);
        _privat = p.PrivatProzent.ToString(Anzeige.Deutsch);
        _mitSatz = p.Steuerfall.BrauchtSatz();
        _still = false;
    }

    public BuchungBearbeiten Eltern => _eltern;

    public Geldbetrag Wert => Anzeige.BetragLesen(Betrag) ?? default;

    /// <summary>Kategorie bringt ihre übliche Steuer mit. Kleinunternehmer weisen keine aus und ziehen keine Vorsteuer.</summary>
    partial void OnKategorieChanged(Kategorie? value)
    {
        if (_still || value is null || _eltern.SteuerVorgegeben) return;
        var fall = value.Steuerfall;
        if (_eltern.Kleinunternehmer && fall == Domain.Steuern.Steuerfall.Steuerpflichtig) fall = _eltern.IstEinnahme ? Domain.Steuern.Steuerfall.Kleinunternehmer : Domain.Steuern.Steuerfall.Ohne;
        Satz = Anzeige.Prozent(value.Satz);
        Steuerfall = _eltern.Steuerfaelle.FirstOrDefault(f => f.Wert == fall);
    }

    partial void OnBetragChanged(string value) => Rechnen();
    partial void OnSatzChanged(string value) => Rechnen();
    partial void OnSteuerChanged(string value) => _eltern.PositionGeaendert();
    partial void OnPrivatChanged(string value) => _eltern.PositionGeaendert();

    partial void OnSteuerfallChanged(Auswahl<Steuerfall>? value)
    {
        MitSatz = value?.Wert.BrauchtSatz() == true;
        Rechnen();
    }

    private void Rechnen()
    {
        if (_still) return;
        if (Steuerfall is { } fall) Steuer = Anzeige.Eingabe(Steuerrechnung.Fuer(fall.Wert, Wert, Anzeige.ZahlLesen(Satz) ?? 0));
        _eltern.PositionGeaendert();
    }

    public Position Lesen(bool betrieblich)
    {
        var betrag = Anzeige.BetragLesen(Betrag) ?? throw new FachlicherFehler("Bitte gib den Betrag so ein: 1.234,56");
        if (!betrieblich) return new(null, null, betrag, Domain.Steuern.Steuerfall.Ohne, 0, default);
        if (Kategorie is null) throw new FachlicherFehler("Bitte wähle eine Kategorie.");
        var fall = Steuerfall?.Wert ?? throw new FachlicherFehler("Bitte wähle, wie die Umsatzsteuer behandelt wird.");
        var satz = fall.BrauchtSatz() ? Anzeige.ZahlLesen(Satz) ?? throw new FachlicherFehler("Bitte gib den Steuersatz als Zahl ein.") : 0;
        var steuer = fall == Domain.Steuern.Steuerfall.Einfuhrumsatzsteuer ? betrag : fall.BrauchtSatz() ? Anzeige.BetragLesen(Steuer) ?? throw new FachlicherFehler("Bitte prüfe den Steuerbetrag.") : default;
        var privat = _eltern.IstEinnahme || string.IsNullOrWhiteSpace(Privat) ? 0 : int.TryParse(Privat, out var p) ? p : throw new FachlicherFehler("Bitte gib den privaten Anteil als ganze Zahl ein.");
        return new(Kategorie.Id, Bereich?.Wert, betrag, fall, satz, steuer, privat);
    }
}

/// <summary>Formular für alle Buchungsarten. Festgeschriebene Buchungen zeigt es nur an.</summary>
public sealed partial class BuchungBearbeiten : Unterseite
{
    private readonly Buchungsdienste _d;
    private readonly Buchung _original;
    private readonly IReadOnlyList<Kontakt> _kontakte;
    private readonly HashSet<Guid> _belegeVorher;
    private bool _geaendert;
    private readonly List<string> _uebernommen = [];
    private int _wirdGelesen;

    [ObservableProperty] private bool _bezahlt;
    [ObservableProperty] private DateTime? _datum;
    [ObservableProperty] private DateTime? _belegdatum;
    [ObservableProperty] private DateTime? _leistungsdatum;
    [ObservableProperty] private Auswahl<long?>? _geldkonto;
    [ObservableProperty] private Auswahl<long?>? _gegenkonto;
    [ObservableProperty] private string _text;
    [ObservableProperty] private string _kontakt;
    [ObservableProperty] private string _belegnummer;
    [ObservableProperty] private string _eurJahr;
    [ObservableProperty] private string _summe = "";
    [ObservableProperty] private string _vorschlagstext = "";

    public BuchungBearbeiten(Buchungsdienste dienste, Buchung buchung, IReadOnlyList<Beleg> belege) : base(dienste.Dialoge)
    {
        (_d, _original) = (dienste, buchung);
        Kleinunternehmer = dienste.IstKleinunternehmer(buchung.Datum ?? buchung.Belegdatum ?? dienste.Heute);
        var benutzt = buchung.Positionen.Select(p => p.KategorieId).ToHashSet();
        Kategorien = [.. dienste.Stammdaten.Kategorien().Where(k => (k.Richtung == Buchungsrichtung.Einnahme) == IstEinnahme && (k.Aktiv || benutzt.Contains(k.Id)))];
        Bereiche = [new(null, "Kein Bereich"), .. dienste.Stammdaten.Bereiche().Where(b => b.Aktiv || buchung.Positionen.Any(p => p.BereichId == b.Id)).Select(b => new Auswahl<long?>(b.Id, b.Name))];
        Steuerfaelle = [.. Enum.GetValues<Steuerfall>().Where(f => IstEinnahme ? f.ErlaubtBeiEinnahme() : f.ErlaubtBeiAusgabe()).Select(f => new Auswahl<Steuerfall>(f, f.Name(IstEinnahme)))];
        Auswahl<long?>[] konten = [.. dienste.Stammdaten.Geldkonten().Where(k => k.Aktiv || k.Id == buchung.GeldkontoId || k.Id == buchung.GegenkontoId).Select(k => new Auswahl<long?>(k.Id, k.Name))];
        Geldkonten = buchung.IstBetrieblich ? [.. konten, new(null, "Ohne Zahlung (z. B. Abschreibung)")] : konten;
        Zielkonten = konten;
        _kontakte = dienste.Stammdaten.Kontakte();
        Kontaktnamen = [.. _kontakte.Where(k => k.Aktiv).Select(k => k.Name).Distinct()];

        _bezahlt = buchung.Datum is not null;
        _datum = Anzeige.AlsZeit(buchung.Datum ?? dienste.Heute);
        _belegdatum = Anzeige.AlsZeit(buchung.Belegdatum);
        _leistungsdatum = Anzeige.AlsZeit(buchung.Leistungsdatum);
        _geldkonto = Geldkonten.FirstOrDefault(k => k.Wert == buchung.GeldkontoId) ?? Geldkonten.FirstOrDefault();
        _gegenkonto = Zielkonten.FirstOrDefault(k => k.Wert == buchung.GegenkontoId) ?? Zielkonten.FirstOrDefault(k => k.Wert != _geldkonto?.Wert);
        _text = buchung.Text;
        _kontakt = _kontakte.FirstOrDefault(k => k.Id == buchung.KontaktId)?.Name ?? "";
        _belegnummer = buchung.Belegnummer;
        _eurJahr = buchung.EurJahr?.ToString(Anzeige.Deutsch) ?? "";
        Positionen = [.. buchung.Positionen.Select(p => new PositionModell(this, p))];
        Belege = [.. belege];
        _belegeVorher = buchung.Id == 0 ? [] : [.. belege.Select(b => b.Id)];
        Positionen.CollectionChanged += Geaendert;
        Belege.CollectionChanged += Geaendert;
        SummeZeigen();
    }

    public override string Titel => (IstNeu, IstStorno) switch { (true, _) => "Neu: " + Art, (_, true) => "Stornobuchung", _ => Art };
    public override bool Ungespeichert => _geaendert && Bearbeitbar;

    public string Art => _original.Art.Name();
    public bool IstNeu => _original.Id == 0;
    public bool IstStorno => _original.StornoVon is not null;
    public bool IstEinnahme => _original.Art == Buchungsart.Einnahme;
    public bool IstAusgabe => _original.Art == Buchungsart.Ausgabe;
    public bool IstUmbuchung => _original.Art == Buchungsart.Umbuchung;
    public bool IstBetrieblich => _original.IstBetrieblich;
    public bool Kleinunternehmer { get; }
    public bool Bearbeitbar => !_original.Fest && _original.RechnungId is null;
    public bool KannStornieren => !IstNeu && _original.Fest && _original is { StornoVon: null, StorniertDurch: null, RechnungId: null };
    public bool KannLoeschen => !IstNeu && Bearbeitbar;
    public bool KannKopieren => !IstNeu && !IstStorno && _original.RechnungId is null;
    public string? Hinweis => _original switch
    {
        { StornoVon: not null } => "Diese Buchung hebt eine andere auf.",
        { StorniertDurch: not null } => "Diese Buchung wurde storniert.",
        { RechnungId: not null } => "Zahlung einer Rechnung. Ändern kannst du sie bei der Rechnung.",
        { Fest: true } => "Diese Buchung ist festgeschrieben. Zum Korrigieren kannst du sie stornieren und neu erfassen.",
        _ => null,
    };

    /// <summary>Bekommt die Id nach dem Speichern.</summary>
    public Action<long>? Gespeichert { get; init; }

    /// <summary>Die Steuer kommt aus einer E-Rechnung und bleibt, wenn der Benutzer die Kategorie wählt.</summary>
    public bool SteuerVorgegeben { get; init; }

    /// <summary>Anschrift aus einer E-Rechnung, falls der Kontakt neu angelegt wird.</summary>
    public Kontakt? KontaktVorlage { get; init; }

    public IReadOnlyList<Kategorie> Kategorien { get; }
    public IReadOnlyList<Auswahl<long?>> Bereiche { get; }
    public bool HatBereiche => Bereiche.Count > 1;
    public IReadOnlyList<Auswahl<Steuerfall>> Steuerfaelle { get; }
    public IReadOnlyList<Auswahl<long?>> Geldkonten { get; }
    public IReadOnlyList<Auswahl<long?>> Zielkonten { get; }
    public IReadOnlyList<string> Kontaktnamen { get; }
    public ObservableCollection<PositionModell> Positionen { get; }
    public ObservableCollection<Beleg> Belege { get; }
    public bool HatMehrere => Positionen.Count > 1;
    public bool HatKamera => _d.Geraet.HatKamera;
    public string Kontaktfeld => IstEinnahme ? "Kunde" : "Lieferant";
    public string Geldkontofeld => _original.Art switch { Buchungsart.Umbuchung => "Von Konto", Buchungsart.Einnahme or Buchungsart.Privateinlage => "Eingang auf", _ => "Bezahlt von" };

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(Bezahlt) or nameof(Datum) or nameof(Belegdatum) or nameof(Leistungsdatum) or nameof(Geldkonto) or nameof(Gegenkonto) or nameof(Text) or nameof(Kontakt) or nameof(Belegnummer) or nameof(EurJahr)) _geaendert = true;
    }

    internal void PositionGeaendert()
    {
        _geaendert = true;
        SummeZeigen();
    }

    private void Geaendert(object? s, NotifyCollectionChangedEventArgs e)
    {
        PositionGeaendert();
        OnPropertyChanged(nameof(HatMehrere));
    }

    private void SummeZeigen() => Summe = "Gesamt " + Anzeige.Euro(new(Positionen?.Sum(p => p.Wert.Cent) ?? 0));

    [RelayCommand]
    private void PositionHinzufuegen() => Positionen.Add(new(this, new(null, Positionen.LastOrDefault()?.Bereich?.Wert, default, Kleinunternehmer ? IstEinnahme ? Steuerfall.Kleinunternehmer : Steuerfall.Ohne : Steuerfall.Steuerpflichtig, 19, default)));

    [RelayCommand]
    private void PositionEntfernen(PositionModell position) => Positionen.Remove(position);

    [RelayCommand]
    private Task Speichern() => Ausfuehren(() =>
    {
        var buchung = Lesen();
        var id = _d.Buchungen.Speichern(buchung);
        foreach (var beleg in Belege.Where(b => !_belegeVorher.Contains(b.Id))) _d.Belege.Zuordnen(beleg.Id, id);
        foreach (var weg in _belegeVorher.Except(Belege.Select(b => b.Id))) _d.Belege.Loesen(weg, id);
        _geaendert = false;
        Gespeichert?.Invoke(id);
        Schliessen();
        Dialoge.Melden("Gespeichert.");
    });

    internal Buchung Lesen()
    {
        int? jahr = string.IsNullOrWhiteSpace(EurJahr) ? null : int.TryParse(EurJahr, out var j) ? j : throw new FachlicherFehler("Bitte gib das Steuerjahr vierstellig ein.");
        var buchung = _original with
        {
            Datum = Bezahlt ? Anzeige.AlsTag(Datum) ?? throw new FachlicherFehler("Bitte gib ein Datum ein.") : null,
            Belegdatum = Anzeige.AlsTag(Belegdatum),
            Leistungsdatum = Anzeige.AlsTag(Leistungsdatum),
            GeldkontoId = Bezahlt ? Geldkonto?.Wert : null,
            GegenkontoId = IstUmbuchung ? Gegenkonto?.Wert : null,
            Text = string.IsNullOrWhiteSpace(Text) ? Ersatztext() : Text.Trim(),
            Belegnummer = Belegnummer.Trim(),
            EurJahr = jahr,
            Positionen = [.. Positionen.Select(p => p.Lesen(IstBetrieblich))],
        };
        // Erst prüfen, dann einen neuen Kontakt anlegen.
        if (buchung.Pruefen() is { Count: > 0 } fehler) throw new FachlicherFehler(string.Join("\n", fehler));
        return buchung with { KontaktId = IstBetrieblich ? KontaktFinden() : null };
    }

    private string Ersatztext() => IstBetrieblich ? !string.IsNullOrWhiteSpace(Kontakt) ? Kontakt.Trim() : Positionen.FirstOrDefault()?.Kategorie?.Name ?? "" : Art;

    private long? KontaktFinden()
    {
        var name = Kontakt.Trim();
        if (name.Length == 0) return null;
        var treffer = _kontakte.Where(k => string.Equals(k.Name, name, StringComparison.CurrentCultureIgnoreCase)).ToList();
        return (treffer.FirstOrDefault(k => k.Id == _original.KontaktId) ?? treffer.FirstOrDefault(k => k.Aktiv))?.Id
            ?? _d.Stammdaten.Speichern(KontaktVorlage?.Name == name ? KontaktVorlage : new Kontakt(0, name, IstEinnahme, !IstEinnahme));
    }

    [RelayCommand]
    private Task Loeschen() => Ausfuehren(async () =>
    {
        if (!await Dialoge.Bestaetigen("Buchung löschen?", "Sie verschwindet aus allen Auswertungen. Im Änderungsprotokoll bleibt sie sichtbar. Belege bleiben erhalten.", "Löschen")) return;
        _d.Buchungen.Loeschen(_original.Id);
        Schliessen();
    });

    [RelayCommand]
    private Task Stornieren() => Ausfuehren(async () =>
    {
        if (!await Dialoge.Bestaetigen("Buchung stornieren?", "Eine Gegenbuchung am selben Tag hebt sie auf. Beide bleiben dauerhaft sichtbar.", "Stornieren")) return;
        _d.Buchungen.Stornieren(_original.Id);
        Schliessen();
        Dialoge.Melden("Storniert. Hast du für diesen Zeitraum schon eine Voranmeldung abgegeben, musst du sie berichtigen.");
    });

    [RelayCommand]
    private void Kopieren()
    {
        var kopie = _original with { Id = 0, Datum = _d.Heute, Belegdatum = null, Leistungsdatum = null, EurJahr = null, Belegnummer = "", Fest = false, StorniertDurch = null, GeldkontoId = _original.GeldkontoId ?? Geldkonten.FirstOrDefault()?.Wert };
        Wechseln(new BuchungBearbeiten(_d, kopie, []) { _geaendert = true });
    }

    [RelayCommand]
    private Task Wiederholen() => Ausfuehren(async () =>
    {
        var buchung = Lesen();
        if (buchung.Datum is not { } tag) throw new FachlicherFehler("Eine Wiederholung braucht ein Zahlungsdatum.");
        var rhythmen = Enum.GetValues<Rhythmus>();
        if (await Dialoge.Waehlen("Regelmäßig wiederholen", "Die nächsten Termine werden dir zur Bestätigung vorgeschlagen. Gebucht wird nichts von allein.", [.. rhythmen.Select(r => r.Name())]) is not { } wahl) return;
        _d.Buchungen.Speichern(new Wiederholung(0, buchung with { Id = 0, Fest = false, StorniertDurch = null }, rhythmen[wahl], tag, null, 1));
        Dialoge.Melden("Wiederholung angelegt. Diese Buchung zählt als erster Termin.");
    });

    [RelayCommand]
    private Task BelegAusDatei() => Ausfuehren(async () =>
    {
        foreach (var datei in await _d.Fenster.DateienOeffnen("Belege wählen", true, "pdf", "jpg", "jpeg", "png", "webp", "xml")) BelegAufnehmen(datei.Name, datei.Inhalt);
    });

    [RelayCommand]
    private Task BelegFoto() => Ausfuehren(async () =>
    {
        if (await _d.Geraet.FotoAufnehmen() is { } foto) BelegAufnehmen($"Foto {_d.Uhr.GetLocalNow():yyyy-MM-dd HH.mm.ss}.jpg", foto);
    });

    [RelayCommand]
    private Task BelegAusVorhandenen() => Ausfuehren(async () =>
    {
        var frei = _d.Belege.Suchen(nurOhneBuchung: true).Where(b => Belege.All(v => v.Id != b.Id)).Take(12).ToList();
        if (frei.Count == 0) throw new FachlicherFehler("Es gibt keine Belege ohne Buchung.");
        if (await Dialoge.Waehlen("Beleg auswählen", "Belege, die noch zu keiner Buchung gehören:", [.. frei.Select(b => b.Name)]) is not { } wahl) return;
        Belege.Add(frei[wahl]);
        Vorschlagen(frei[wahl]);
    });

    /// <summary>Endet, wenn der zuletzt angehängte Beleg gelesen ist.</summary>
    public Task Vorschlag { get; private set; } = Task.CompletedTask;

    /// <summary>Füllt leere Felder einer neuen Buchung aus dem Beleg. Was der Benutzer eingegeben hat, bleibt.</summary>
    public void Vorschlagen(Beleg beleg, Belegangaben? bekannt = null)
    {
        if (IstNeu && IstBetrieblich && !SteuerVorgegeben) Vorschlag = NachBeleg(Vorschlag, beleg, bekannt);
    }

    private async Task NachBeleg(Task vorher, Beleg beleg, Belegangaben? bekannt)
    {
        if (bekannt is null)
        {
            _wirdGelesen++;
            VorschlagZeigen();
            // Nacheinander, damit bei mehreren Belegen der erste zählt.
            await vorher;
            bekannt = await _d.Erkennen(beleg);
            _wirdGelesen--;
        }
        // Inzwischen kann der Beleg wieder entfernt worden sein.
        if (Belege.Any(b => b.Id == beleg.Id)) Uebernehmen(beleg.Datum ?? bekannt.Datum, bekannt);
        VorschlagZeigen();
    }

    private void Uebernehmen(DateOnly? belegtag, Belegangaben angaben)
    {
        if (angaben.Betrag is { } betrag && Positionen is [{ Betrag: "" } position])
        {
            position.Betrag = Anzeige.Eingabe(betrag);
            _uebernommen.Add("Betrag");
        }
        if (belegtag is { } tag && Belegdatum is null)
        {
            Belegdatum = Anzeige.AlsZeit(tag);
            // Bei einem Kontoumsatz steht der Tag der Zahlung schon fest.
            if (_original.Betrag == Geldbetrag.Null && Anzeige.AlsTag(Datum) == _original.Datum) Datum = Belegdatum;
            _uebernommen.Add("Datum");
        }
        if (IstAusgabe && angaben.Lieferant.Length > 0 && string.IsNullOrWhiteSpace(Kontakt))
        {
            Kontakt = angaben.Lieferant;
            _uebernommen.Add("Lieferant");
        }
    }

    private void VorschlagZeigen() => Vorschlagstext = _wirdGelesen > 0 ? "Der Beleg wird gelesen …"
        : _uebernommen.Count == 0 ? ""
        : $"Aus dem Beleg übernommen: {string.Join(", ", _uebernommen)}. Bitte vergleiche das mit dem Beleg{(_uebernommen.Contains("Datum") ? ", auch den Tag der Zahlung" : "")}.";

    private void BelegAufnehmen(string name, byte[] inhalt)
    {
        var beleg = _d.Belege.Aufnehmen(name, inhalt);
        if (Belege.All(b => b.Id != beleg.Id)) Belege.Add(beleg);
        Vorschlagen(beleg);
        if (beleg.Buchungen.Count > 0 && !beleg.Buchungen.Contains(_original.Id)) Dialoge.Melden("Achtung: Dieser Beleg gehört schon zu einer anderen Buchung.", fehler: true);
    }

    [RelayCommand] private void BelegEntfernen(Beleg beleg) => Belege.Remove(beleg);

    [RelayCommand]
    private void BelegZeigen(Beleg beleg) => Wechseln(new BelegAnsehen(_d, beleg) { Vorher = this });
}
