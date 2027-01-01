using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnLedger.Application.Buchen;
using OwnLedger.Domain.Stammdaten;
using OwnLedger.Presentation.Buchen;
using OwnLedger.Presentation.Grundlage;
using OwnLedger.Presentation.Navigation;

namespace OwnLedger.Presentation.Stammdaten;

public sealed record Kontaktzeile(Kontakt Kontakt)
{
    public string Name => Kontakt.Name;
    public string Zusatz => string.Join(", ", new[] { Kontakt.IstKunde ? "Kunde" : "", Kontakt.IstLieferant ? "Lieferant" : "", Kontakt.Ort, Kontakt.Aktiv ? "" : "stillgelegt" }.Where(t => t.Length > 0));

    /// <summary>Diesen Text liest die Vorlesefunktion des Geräts.</summary>
    public override string ToString() => Anzeige.Vorlesen(Name, Zusatz);
}

public sealed partial class KontakteSeite(Buchungsdienste dienste) : Seite(dienste.Dialoge)
{
    public override string Titel => "Kontakte";
    public override string Symbol => "M12 12a4.500 4.500 0 1 0 0-9 4.500 4.500 0 0 0 0 9z M3.500 21c0-4.700 3.800-7.500 8.500-7.500s8.500 2.800 8.500 7.500z";
    public override int Reihenfolge => 40;

    [ObservableProperty] private string _suche = "";
    [ObservableProperty] private bool _mitStillgelegten;
    [ObservableProperty] private IReadOnlyList<Kontaktzeile> _zeilen = [];
    [ObservableProperty] private Kontaktzeile? _gewaehlt;
    [ObservableProperty] private bool _leer;

    public override void Laden()
    {
        Zeilen = [.. dienste.Stammdaten.Kontakte().Where(k => (k.Aktiv || MitStillgelegten) && $"{k.Name} {k.Zusatz} {k.Ort} {k.Email}".Contains(Suche.Trim(), StringComparison.CurrentCultureIgnoreCase)).Select(k => new Kontaktzeile(k))];
        Leer = Zeilen.Count == 0;
    }

    partial void OnSucheChanged(string value) => Laden();
    partial void OnMitStillgelegtenChanged(bool value) => Laden();

    partial void OnGewaehltChanged(Kontaktzeile? value)
    {
        if (value is null) return;
        Unterseite = new KontaktBearbeiten(dienste, value.Kontakt);
        Gewaehlt = null;
    }

    [RelayCommand] private void Neu() => Unterseite = new KontaktBearbeiten(dienste, new Kontakt(0, "", true, false));
}

public sealed partial class KontaktBearbeiten : Unterseite
{
    /// <summary>Bekommt die Id nach dem Speichern, wenn ein anderes Formular den Kontakt braucht.</summary>
    public Action<long>? Gespeichert { get; init; }

    private readonly Buchungsdienste _d;
    private readonly Kontakt _original;

    [ObservableProperty] private string _name;
    [ObservableProperty] private bool _istKunde;
    [ObservableProperty] private bool _istLieferant;
    [ObservableProperty] private string _zusatz;
    [ObservableProperty] private string _strasse;
    [ObservableProperty] private string _plz;
    [ObservableProperty] private string _ort;
    [ObservableProperty] private string _land;
    [ObservableProperty] private string _ustId;
    [ObservableProperty] private string _email;
    [ObservableProperty] private string _telefon;
    [ObservableProperty] private string _kaeuferreferenz;
    [ObservableProperty] private string _notiz;
    [ObservableProperty] private bool _aktiv;

    public KontaktBearbeiten(Buchungsdienste dienste, Kontakt k) : base(dienste.Dialoge)
    {
        (_d, _original) = (dienste, k);
        (_name, _istKunde, _istLieferant, _zusatz, _strasse, _plz, _ort, _land) = (k.Name, k.IstKunde, k.IstLieferant, k.Zusatz, k.Strasse, k.Plz, k.Ort, k.Land);
        (_ustId, _email, _telefon, _kaeuferreferenz, _notiz, _aktiv) = (k.UstId, k.Email, k.Telefon, k.Kaeuferreferenz, k.Notiz, k.Aktiv);
        Buchungen = k.Id == 0 ? [] : [.. dienste.Buchungen.Suchen(new Buchungsfilter(KontaktId: k.Id)).Take(20)];
    }

    public override string Titel => _original.Id == 0 ? "Neuer Kontakt" : "Kontakt";
    public override bool Ungespeichert => Lesen() != _original;
    public bool KannEntfernen => _original.Id != 0;
    public IReadOnlyList<Buchungszeile> Buchungen { get; }

    private Kontakt Lesen() => new(_original.Id, Name.Trim(), IstKunde, IstLieferant, Zusatz.Trim(), Strasse.Trim(), Plz.Trim(), Ort.Trim(), Land.Trim(), UstId.Trim(), Email.Trim(), Telefon.Trim(), Kaeuferreferenz.Trim(), Notiz, Aktiv);

    [RelayCommand] private Task Speichern() => Ausfuehren(() => { var id = _d.Stammdaten.Speichern(Lesen()); Gespeichert?.Invoke(id); Schliessen(); });

    [RelayCommand]
    private Task Entfernen() => Ausfuehren(async () =>
    {
        if (!await Dialoge.Bestaetigen("Kontakt entfernen?", "Gibt es schon Buchungen dazu, wird er nur stillgelegt und nicht mehr vorgeschlagen.", "Entfernen")) return;
        Dialoge.Melden(_d.Stammdaten.Entfernen(_original) ? "Kontakt gelöscht." : "Der Kontakt wird noch gebraucht und ist jetzt stillgelegt.");
        Schliessen();
    });
}
