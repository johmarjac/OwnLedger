using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnLedger.Application;
using OwnLedger.Application.Buchen;
using OwnLedger.Application.Tresor;
using OwnLedger.Presentation.Bank;
using OwnLedger.Presentation.Grundlage;

namespace OwnLedger.Presentation.Navigation;

/// <summary>Navigation bei geöffnetem Tresor.</summary>
public sealed partial class HauptModell : Modell
{
    private const int PlaetzeSchmal = 5;

    private readonly ISeite[] _alle;
    private readonly Modulverwaltung _module;
    private readonly MehrSeite _mehr;
    private readonly ITresordienst _tresor;
    private readonly IBelegtexte _texte;

    [ObservableProperty] private bool _schmal;
    [ObservableProperty] private IReadOnlyList<ISeite> _seiten = [];

    /// <summary>Einträge der sichtbaren Leiste. Schmale Bildschirme zeigen die wichtigsten und „Mehr“.</summary>
    [ObservableProperty] private IReadOnlyList<ISeite> _leiste = [];
    [ObservableProperty] private ISeite? _gewaehlt;
    [ObservableProperty] private ISeite? _aktuell;
    [ObservableProperty] private object? _inhalt;
    [ObservableProperty] private string _kopf = "";
    [ObservableProperty] private bool _kannZurueck;

    public HauptModell(IEnumerable<ISeite> seiten, Modulverwaltung module, ITresordienst tresor, IDialoge dialoge, Abgleichsteuerung abgleich, IBelegtexte texte) : base(dialoge)
    {
        _alle = [.. seiten.OrderBy(s => s.Reihenfolge)];
        (_module, _tresor, _texte, Abgleich) = (module, tresor, texte, abgleich);
        _mehr = new MehrSeite(dialoge) { Oeffnen = s => Aktuell = s };
        foreach (var seite in _alle) seite.PropertyChanged += SeiteGeaendert;
        _module.Geaendert += (_, _) => Aktualisieren();
        _tresor.DatenErsetzt += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => Aktuell?.Laden());
        Aktualisieren();
    }

    public Abgleichsteuerung Abgleich { get; }

    /// <summary>Nach dem Entsperren: erste Seite, keine Reste vom letzten Mal.</summary>
    public void Beginnen()
    {
        foreach (var seite in _alle) seite.Unterseite = null;
        Aktualisieren();
        Aktuell = null;
        Aktuell = Seiten.FirstOrDefault();
        _ = _texte.Erschliessen();
    }

    public void Zeigen<T>() where T : ISeite
    {
        if (Seiten.OfType<T>().FirstOrDefault() is not { } seite) return;
        if (ReferenceEquals(seite, Aktuell)) seite.Laden();
        else Aktuell = seite;
    }

    /// <summary>Öffnet eine Datei, die eine andere App übergeben hat, als Kontoauszug.</summary>
    public async Task KontoauszugOeffnen(GewaehlteDatei datei)
    {
        if (Seiten.OfType<BankSeite>().FirstOrDefault() is not { } bank) return;
        if (bank.Unterseite is { Ungespeichert: true } && !await Dialoge.Bestaetigen("Eingaben verwerfen?", "Unter „Bank“ sind Änderungen noch nicht gespeichert.", "Verwerfen")) return;
        bank.Unterseite = null;
        Aktuell = bank;
        await bank.Einlesen(datei);
    }

    [RelayCommand]
    private async Task ZurueckGehen() => await Zurueck();

    /// <summary>Liefert false, wenn es nichts zum Zurückgehen gibt.</summary>
    public async Task<bool> Zurueck()
    {
        if (Aktuell?.Unterseite is { } unterseite)
        {
            if (!unterseite.Ungespeichert || await Dialoge.Bestaetigen("Eingaben verwerfen?", "Deine Änderungen auf dieser Seite sind noch nicht gespeichert.", "Verwerfen"))
                if (Aktuell is { } seite) seite.Unterseite = unterseite.Vorher;
            return true;
        }
        if (Aktuell is not null && Seiten.Count > 0 && Aktuell != Leiste[0])
        {
            Aktuell = Leiste.Contains(Aktuell) ? Leiste[0] : _mehr;
            return true;
        }
        return false;
    }

    partial void OnSchmalChanged(bool value) => Aktualisieren();

    partial void OnGewaehltChanged(ISeite? value)
    {
        if (value is not null && (value != _mehr || Aktuell is null || Leiste.Contains(Aktuell))) Aktuell = value;
    }

    partial void OnAktuellChanged(ISeite? value)
    {
        value?.Laden();
        Anzeigen();
    }

    private void SeiteGeaendert(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ISeite.Unterseite) || s is not ISeite seite) return;
        if (seite.Unterseite is { } unterseite)
        {
            (unterseite.BeimSchliessen, unterseite.BeimWechseln) = (() => seite.Unterseite = unterseite.Vorher, ziel => seite.Unterseite = ziel);
            unterseite.Angezeigt();
        }
        else if (ReferenceEquals(seite, Aktuell)) seite.Laden();
        Anzeigen();
    }

    private void Anzeigen()
    {
        Inhalt = (object?)Aktuell?.Unterseite ?? Aktuell;
        Kopf = Aktuell?.Unterseite?.Titel ?? Aktuell?.Titel ?? "";
        KannZurueck = Aktuell?.Unterseite is not null || (Schmal && Aktuell is not null && !Leiste.Contains(Aktuell));
        Gewaehlt = Aktuell is null ? null : Leiste.Contains(Aktuell) ? Aktuell : _mehr;
    }

    private void Aktualisieren()
    {
        var bisher = Aktuell;
        Seiten = [.. _alle.Where(s => s.ModulId is null || _module.IstAktiv(s.ModulId))];
        var teilen = Schmal && Seiten.Count > PlaetzeSchmal;
        _mehr.Seiten = teilen ? [.. Seiten.Skip(PlaetzeSchmal - 1)] : [];
        Leiste = teilen ? [.. Seiten.Take(PlaetzeSchmal - 1), _mehr] : Seiten;
        if (bisher is null) return;
        var ziel = Seiten.Contains(bisher) || (bisher == _mehr && teilen) ? bisher : Seiten.FirstOrDefault();
        if (ziel != Aktuell) Aktuell = ziel;
        else Anzeigen();
    }
}

/// <summary>Weitere Seiten auf schmalen Bildschirmen.</summary>
public sealed partial class MehrSeite(IDialoge dialoge) : Seite(dialoge)
{
    public override string Titel => "Mehr";
    public override string Symbol => "M4 6h16v2H4z M4 11h16v2H4z M4 16h16v2H4z";
    public override int Reihenfolge => int.MaxValue;

    [ObservableProperty] private IReadOnlyList<ISeite> _seiten = [];

    public Action<ISeite>? Oeffnen { get; init; }

    [RelayCommand] private void Zeigen(ISeite seite) => Oeffnen?.Invoke(seite);
}
