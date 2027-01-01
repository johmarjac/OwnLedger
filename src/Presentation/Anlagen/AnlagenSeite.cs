using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnLedger.Application;
using OwnLedger.Application.Auswertungen;
using OwnLedger.Domain;
using OwnLedger.Domain.Buchen;
using OwnLedger.Domain.Steuern;
using OwnLedger.Presentation.Buchen;
using OwnLedger.Presentation.Grundlage;
using OwnLedger.Presentation.Navigation;

namespace OwnLedger.Presentation.Anlagen;

public sealed record Anlagenanzeige(Anlage Anlage, string Name, string Buchwert, string Zusatz, string Abschreibung)
{
    /// <summary>Diesen Text liest die Vorlesefunktion des Geräts.</summary>
    public override string ToString() => Anzeige.Vorlesen(Name, Zusatz, Buchwert, Abschreibung);
}

public sealed record Kaufzeile(Buchung Buchung, string Text, string Betrag, string Tag);

/// <summary>Anlagenverzeichnis: was abgeschrieben wird und wie viel es noch wert ist.</summary>
public sealed partial class AnlagenSeite(IAnlagen anlagen, Buchungsdienste buchen) : Seite(buchen.Dialoge)
{
    private bool _laedt;

    public override string Titel => "Anlagen";
    public override string Symbol => "M3 4h18v12H3z M5 6v8h14V6z M8 18h8v2H8z";
    public override int Reihenfolge => 45;

    [ObservableProperty] private IReadOnlyList<int> _jahre = [];
    [ObservableProperty] private int _jahr;
    [ObservableProperty] private IReadOnlyList<Anlagenanzeige> _zeilen = [];
    [ObservableProperty] private Anlagenanzeige? _gewaehlt;
    [ObservableProperty] private IReadOnlyList<Kaufzeile> _kaeufe = [];
    [ObservableProperty] private string _summe = "";
    [ObservableProperty] private bool _leer;

    public override void Laden()
    {
        _laedt = true;
        var alle = anlagen.Alle();
        var erstes = alle.Select(a => a.AngeschafftAm.Year).Append(buchen.Heute.Year).Min();
        Jahre = [.. Enumerable.Range(erstes, buchen.Heute.Year - erstes + 1).Reverse()];
        if (!Jahre.Contains(Jahr)) Jahr = buchen.Heute.Year;
        _laedt = false;
        Kaeufe = [.. anlagen.OhneAnlage().Select(b => new Kaufzeile(b, b.Text, Anzeige.Euro(b.Betrag), Anzeige.Datum(b.Datum ?? b.Belegdatum!.Value)))];
        Zeigen();
    }

    partial void OnJahrChanged(int value) { if (!_laedt) Zeigen(); }

    partial void OnGewaehltChanged(Anlagenanzeige? value)
    {
        if (value is null) return;
        Unterseite = new AnlageBearbeiten(anlagen, buchen, value.Anlage);
        Gewaehlt = null;
    }

    private void Zeigen()
    {
        var zeilen = anlagen.Verzeichnis(Jahr);
        Zeilen = [.. zeilen.Select(z => new Anlagenanzeige(z.Anlage, z.Anlage.Name, Anzeige.Euro(z.Ende),
            z.Anlage.AbgangAm?.Year == Jahr ? $"Abgang am {Anzeige.Datum(z.Anlage.AbgangAm.Value)}" : $"Seit {Anzeige.Datum(z.Anlage.AngeschafftAm)}, {Anzeige.Euro(z.Anlage.Kosten)}",
            z.Abschreibung.Cent == 0 ? "" : $"Abschreibung {Anzeige.Euro(z.Abschreibung)}"))];
        Leer = Zeilen.Count == 0 && Kaeufe.Count == 0;
        Summe = Zeilen.Count == 0 ? "" : $"Abschreibung {Jahr}: {Anzeige.Euro(new(zeilen.Sum(z => z.Abschreibung.Cent)))}. Buchwert am Jahresende: {Anzeige.Euro(new(zeilen.Sum(z => z.Ende.Cent)))}.";
    }

    [RelayCommand] private void Neu() => Unterseite = new AnlageBearbeiten(anlagen, buchen, new Anlage(0, "", Anlagenart.Beweglich, Abschreibungsart.Linear, buchen.Heute, default));
    [RelayCommand] private void Erfassen(Kaufzeile kauf) => Unterseite = new AnlageBearbeiten(anlagen, buchen, anlagen.Vorlage(kauf.Buchung));

    [RelayCommand]
    private Task CsvSpeichern() => Ausfuehren(async () =>
    {
        var inhalt = anlagen.AlsCsv(Jahr);
        await buchen.Fenster.DateiSpeichern("Als CSV speichern", $"Anlagenverzeichnis {Jahr}.csv", async ziel => await ziel.WriteAsync(inhalt));
    });
}

public sealed record Planzeile(string Jahr, string Abschreibung, string Buchwert);

public sealed partial class AnlageBearbeiten : Unterseite
{
    private readonly IAnlagen _anlagen;
    private readonly Buchungsdienste _d;
    private readonly Anlage _original;

    [ObservableProperty] private string _name;
    [ObservableProperty] private Auswahl<Anlagenart> _art;
    [ObservableProperty] private Auswahl<Abschreibungsart> _methode;
    [ObservableProperty] private DateTime? _angeschafft;
    [ObservableProperty] private string _kosten;
    [ObservableProperty] private string _jahre;
    [ObservableProperty] private string _prozent;
    [ObservableProperty] private bool _uebernommen;
    [ObservableProperty] private string _uebernommenBis;
    [ObservableProperty] private string _abgeschrieben;
    [ObservableProperty] private DateTime? _abgang;
    [ObservableProperty] private string _notiz;
    [ObservableProperty] private bool _brauchtJahre;
    [ObservableProperty] private bool _istDegressiv;
    [ObservableProperty] private string _hinweis = "";
    [ObservableProperty] private string? _planfehler;
    [ObservableProperty] private IReadOnlyList<Planzeile> _plan = [];

    public AnlageBearbeiten(IAnlagen anlagen, Buchungsdienste dienste, Anlage a) : base(dienste.Dialoge)
    {
        (_anlagen, _d, _original) = (anlagen, dienste, a);
        (_name, _notiz, _uebernommen) = (a.Name, a.Notiz, a.UebernommenBis is not null);
        (_art, _methode) = (Arten.First(x => x.Wert == a.Art), Methoden.First(x => x.Wert == a.Methode));
        (_angeschafft, _abgang) = (Anzeige.AlsZeit(a.AngeschafftAm), Anzeige.AlsZeit(a.AbgangAm));
        _kosten = a.Kosten.Cent == 0 ? "" : Anzeige.Eingabe(a.Kosten);
        _jahre = a.Jahre == 0 ? "" : a.Jahre.ToString(Anzeige.Deutsch);
        _prozent = a.Prozent == 0 ? "" : Anzeige.Prozent(a.Prozent);
        _uebernommenBis = a.UebernommenBis?.ToString(Anzeige.Deutsch) ?? "";
        _abgeschrieben = a.Abgeschrieben.Cent == 0 ? "" : Anzeige.Eingabe(a.Abgeschrieben);
        Rechnen();
    }

    public override string Titel => _original.Id == 0 ? "Neue Anlage" : "Anlage";
    public bool KannLoeschen => _original.Id != 0;
    public bool HatBuchung => _original.BuchungId is not null;
    public Auswahl<Anlagenart>[] Arten { get; } = [.. Enum.GetValues<Anlagenart>().Select(a => new Auswahl<Anlagenart>(a, a.Name()))];
    public Auswahl<Abschreibungsart>[] Methoden { get; } = [.. Enum.GetValues<Abschreibungsart>().Select(a => new Auswahl<Abschreibungsart>(a, a.Name()))];

    public override bool Ungespeichert
    {
        get { try { return Lesen() != _original; } catch (FachlicherFehler) { return true; } }
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(Art) or nameof(Methode) or nameof(Angeschafft) or nameof(Kosten) or nameof(Jahre) or nameof(Prozent) or nameof(Uebernommen) or nameof(UebernommenBis) or nameof(Abgeschrieben) or nameof(Abgang) or nameof(Name)) Rechnen();
    }

    private Anlage Lesen()
    {
        static Geldbetrag betrag(string text, string feld) => text.Trim().Length == 0 ? default : Anzeige.BetragLesen(text) ?? throw new FachlicherFehler($"Bitte prüfe {feld}.");
        int zahl(string text, string feld) => text.Trim().Length == 0 ? 0 : int.TryParse(text, out var n) ? n : throw new FachlicherFehler($"Bitte gib {feld} als ganze Zahl ein.");
        var methode = Methode.Wert;
        return _original with
        {
            Name = Name.Trim(), Art = Art.Wert, Methode = methode, Notiz = Notiz,
            AngeschafftAm = Anzeige.AlsTag(Angeschafft) ?? throw new FachlicherFehler("Bitte wähle den Tag der Anschaffung."),
            Kosten = betrag(Kosten, "die Anschaffungskosten"),
            Jahre = methode is Abschreibungsart.Linear or Abschreibungsart.Degressiv ? zahl(Jahre, "die Nutzungsdauer") : 0,
            Prozent = methode == Abschreibungsart.Degressiv ? Prozent.Trim().Length == 0 ? 0 : Anzeige.ZahlLesen(Prozent) ?? throw new FachlicherFehler("Bitte prüfe den Satz.") : 0,
            UebernommenBis = Uebernommen ? zahl(UebernommenBis, "das Jahr") : null,
            Abgeschrieben = Uebernommen ? betrag(Abgeschrieben, "die bisherige Abschreibung") : default,
            AbgangAm = Anzeige.AlsTag(Abgang),
        };
    }

    private void Rechnen()
    {
        if (Art is null || Methode is null) return;
        BrauchtJahre = Methode.Wert is Abschreibungsart.Linear or Abschreibungsart.Degressiv;
        IstDegressiv = Methode.Wert == Abschreibungsart.Degressiv;
        Hinweis = Methode.Wert switch
        {
            Abschreibungsart.Linear => "Die Nutzungsdauer steht in den AfA-Tabellen des Bundesfinanzministeriums. Ziehst du keine Vorsteuer ab, gehört die Umsatzsteuer zu den Kosten.",
            Abschreibungsart.Degressiv => "Nur bewegliche Güter mit Anschaffung vom 01.07.2025 bis 31.12.2027. Der Satz beträgt höchstens das Dreifache des linearen und höchstens 30 % (§ 7 Abs. 2 EStG). Der Wechsel zu gleichen Beträgen geschieht, sobald er mehr bringt.",
            Abschreibungsart.Sammelposten => "Über 250 € bis 1.000 € netto. Gilt dann für alle solchen Güter des Jahres (§ 6 Abs. 2a EStG).",
            Abschreibungsart.Sofort => "Für Computer samt Zubehör und für Software darf eine Nutzungsdauer von einem Jahr angenommen und alles im Jahr der Anschaffung abgezogen werden (BMF vom 22.02.2022).",
            _ => "Der Wert bleibt stehen, bis das Gut ausscheidet.",
        };
        try
        {
            var a = Lesen();
            if (a.Pruefen().Where(f => a.Name.Length > 0 || !f.Contains("Bezeichnung")).FirstOrDefault() is { } fehler) (Planfehler, Plan) = (a.Kosten.Cent == 0 ? null : fehler, []);
            else
            {
                var bis = Math.Max(_d.Heute.Year, a.AngeschafftAm.Year);
                Planfehler = null;
                Plan = [.. a.Plan(a.Methode == Abschreibungsart.Keine ? a.AbgangAm?.Year ?? bis : 2200).Select(p => new Planzeile(p.Jahr.ToString(Anzeige.Deutsch),
                    Anzeige.Euro(p.Abschreibung) + (p.Restbuchwert.Cent == 0 ? "" : $" + Rest {Anzeige.Euro(p.Restbuchwert)}"), Anzeige.Euro(p.Buchwert)))];
            }
        }
        catch (FachlicherFehler e) { (Planfehler, Plan) = (e.Message, []); }
    }

    [RelayCommand] private void Hoechstsatz() => Prozent = int.TryParse(Jahre, out var n) ? Anzeige.Prozent(Anlage.HoechstsatzDegressiv(n)) : Prozent;

    [RelayCommand] private void BuchungZeigen() => Wechseln(_d.Oeffnen(_original.BuchungId!.Value, this));

    [RelayCommand]
    private Task Speichern() => Ausfuehren(async () =>
    {
        var a = Lesen();
        // Geänderte Vorjahre passen nicht mehr zur abgegebenen Erklärung.
        if (_original.Id != 0 && Vorjahre(a) != Vorjahre(_original)
            && !await Dialoge.Bestaetigen("Frühere Jahre ändern?", "Die Änderung betrifft auch Abschreibungen aus Vorjahren. Hast du dafür schon eine EÜR abgegeben, stimmt sie danach nicht mehr mit OwnLedger überein.", "Trotzdem ändern")) return;
        _anlagen.Speichern(a);
        Schliessen();
        Dialoge.Melden("Gespeichert.");
    });

    private string Vorjahre(Anlage a) => string.Join("|", a.Plan(_d.Heute.Year - 1).Select(p => (p.Jahr, p.Abschreibung.Cent, p.Restbuchwert.Cent)));

    [RelayCommand]
    private Task Loeschen() => Ausfuehren(async () =>
    {
        if (!await Dialoge.Bestaetigen("Anlage löschen?", "Damit verschwinden auch ihre Abschreibungen aus allen Jahren. Ist das Gut verkauft oder verschrottet, trage stattdessen den Abgang ein.", "Löschen")) return;
        _anlagen.Loeschen(_original.Id);
        Schliessen();
    });
}
