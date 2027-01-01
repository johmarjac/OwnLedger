using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnLedger.Application;
using OwnLedger.Domain;
using OwnLedger.Domain.Rechnungen;
using OwnLedger.Presentation.Buchen;
using OwnLedger.Presentation.Grundlage;
using OwnLedger.Presentation.Navigation;

namespace OwnLedger.Presentation.Rechnungen;

public sealed partial class MahnungSchreiben : Unterseite
{
    private readonly Rechnungsdienste _d;
    private readonly Mahnung _vorlage;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(MitKosten))] private Auswahl<int> _stufe;
    [ObservableProperty] private DateTime? _datum;
    [ObservableProperty] private DateTime? _frist;
    [ObservableProperty] private string _text;
    [ObservableProperty] private string _gebuehr = "";
    [ObservableProperty] private string _zinsen = "";
    [ObservableProperty] private string _summe = "";

    public MahnungSchreiben(Rechnungsdienste dienste, Mahnung vorlage) : base(dienste.Buchen.Dialoge)
    {
        (_d, _vorlage) = (dienste, vorlage);
        Stufen = [.. Enumerable.Range(1, Mahnung.HoechsteStufe).Select(s => new Auswahl<int>(s, (vorlage with { Stufe = s }).Titel))];
        (_stufe, _datum, _frist, _text) = (Stufen[vorlage.Stufe - 1], Anzeige.AlsZeit(vorlage.Datum), Anzeige.AlsZeit(vorlage.Frist), vorlage.Text);
        SummeZeigen();
    }

    public override string Titel => "Mahnen";
    public IReadOnlyList<Auswahl<int>> Stufen { get; }
    public bool MitKosten => Stufe.Wert > 1;

    partial void OnStufeChanged(Auswahl<int>? oldValue, Auswahl<int> newValue)
    {
        // Ein selbst geschriebener Text bleibt beim Wechsel der Stufe stehen.
        if (oldValue is not null && Text == Mahnung.Vorlagentext(oldValue.Wert)) Text = Mahnung.Vorlagentext(newValue.Wert);
        SummeZeigen();
    }

    partial void OnGebuehrChanged(string value) => SummeZeigen();
    partial void OnZinsenChanged(string value) => SummeZeigen();

    private static Geldbetrag? Kosten(string text) => string.IsNullOrWhiteSpace(text) ? default(Geldbetrag) : Anzeige.BetragLesen(text);

    private void SummeZeigen() => Summe = !MitKosten ? $"Zu zahlen {Anzeige.Euro(_vorlage.Offen)}" : Kosten(Gebuehr) is { } g && Kosten(Zinsen) is { } z ? $"Zu zahlen {Anzeige.Euro(_vorlage.Offen + g + z)}" : "";

    private Mahnung Lesen()
    {
        static Geldbetrag betrag(string text) => Kosten(text) ?? throw new FachlicherFehler("Bitte gib den Betrag so ein: 5,00");
        return _vorlage with
        {
            Stufe = Stufe.Wert,
            Datum = Anzeige.AlsTag(Datum) ?? throw new FachlicherFehler("Bitte gib ein Datum ein."),
            Frist = Anzeige.AlsTag(Frist) ?? throw new FachlicherFehler("Bitte gib an, bis wann gezahlt werden soll."),
            Text = Text.Trim(),
            Gebuehr = MitKosten ? betrag(Gebuehr) : default,
            Zinsen = MitKosten ? betrag(Zinsen) : default,
        };
    }

    [RelayCommand]
    private Task Vorschau() => Ausfuehren(async () =>
    {
        var pdf = _d.Mahnungen.Vorschau(Lesen());
        if (await _d.Buchen.Geraet.PdfAnzeigen(pdf, 5) is { } seiten) Wechseln(new Dokumentvorschau(Dialoge, "Vorschau", await BelegAnsehen.Seitenbilder(seiten)) { Vorher = this });
        else await _d.Buchen.Fenster.DateiSpeichern("Vorschau speichern", "Mahnung.pdf", async ziel => await ziel.WriteAsync(pdf));
    });

    [RelayCommand]
    private Task Erstellen() => Ausfuehren(async () =>
    {
        var m = Lesen();
        var id = _d.Mahnungen.Erstellen(m);
        Schliessen();
        await _d.Buchen.Fenster.DateiSpeichern("Mahnung speichern", $"{m.Titel}.pdf", async ziel => await ziel.WriteAsync(await Task.Run(() => _d.Mahnungen.Dokument(id))));
    });
}
