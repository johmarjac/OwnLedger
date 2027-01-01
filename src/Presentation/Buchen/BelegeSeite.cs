using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnLedger.Application;
using OwnLedger.Application.Buchen;
using OwnLedger.Domain.Buchen;
using OwnLedger.Presentation.Grundlage;
using OwnLedger.Presentation.Navigation;

namespace OwnLedger.Presentation.Buchen;

public sealed record Belegzeile(Beleg Beleg)
{
    public string Name => Beleg.Name;
    public string Zusatz => (Beleg.Datum is { } d ? Anzeige.Datum(d) : "Aufgenommen " + Anzeige.Datum(DateOnly.FromDateTime(Beleg.Hinzugefuegt.LocalDateTime))) + (Beleg.Notiz.Length > 0 ? ", " + Beleg.Notiz : "");
    public bool OhneBuchung => Beleg.Buchungen.Count == 0 && !Beleg.IstRechnung;

    /// <summary>Diesen Text liest die Vorlesefunktion des Geräts.</summary>
    public override string ToString() => Anzeige.Vorlesen(Name, Zusatz, OhneBuchung ? "ohne Buchung" : "");
}

public sealed partial class BelegeSeite(Buchungsdienste dienste) : Seite(dienste.Dialoge)
{
    public override string Titel => "Belege";
    public override string Symbol => "M6 2h9l5 5v15H6V2zm8 1.500V8h4.500z M9 12h8v1.500H9z M9 16h8v1.500H9z";
    public override int Reihenfolge => 30;

    [ObservableProperty] private string _suche = "";
    [ObservableProperty] private bool _nurOhneBuchung;
    [ObservableProperty] private IReadOnlyList<Belegzeile> _zeilen = [];
    [ObservableProperty] private Belegzeile? _gewaehlt;
    [ObservableProperty] private bool _leer;

    public bool HatKamera => dienste.Geraet.HatKamera;

    public override void Laden()
    {
        Zeilen = [.. dienste.Belege.Suchen(Suche, NurOhneBuchung).Select(b => new Belegzeile(b))];
        Leer = Zeilen.Count == 0;
    }

    partial void OnSucheChanged(string value) => Laden();
    partial void OnNurOhneBuchungChanged(bool value) => Laden();

    partial void OnGewaehltChanged(Belegzeile? value)
    {
        if (value is null) return;
        Unterseite = new BelegAnsehen(dienste, value.Beleg);
        Gewaehlt = null;
    }

    [RelayCommand]
    private Task AusDatei() => Ausfuehren(async () =>
    {
        var dateien = await dienste.Fenster.DateienOeffnen("Belege wählen", true, "pdf", "jpg", "jpeg", "png", "webp", "xml");
        var vorher = dienste.Belege.Suchen().Count;
        foreach (var datei in dateien) dienste.Belege.Aufnehmen(datei.Name, datei.Inhalt);
        Laden();
        var neu = dienste.Belege.Suchen().Count - vorher;
        if (dateien.Count > neu) Dialoge.Melden($"{neu} aufgenommen, {dateien.Count - neu} waren schon vorhanden.");
    });

    /// <summary>Für Dateien, die eine andere App an OwnLedger übergibt.</summary>
    public Task Aufnehmen(GewaehlteDatei datei) => Ausfuehren(() =>
    {
        var vorher = dienste.Belege.Suchen().Count;
        Unterseite = new BelegAnsehen(dienste, dienste.Belege.Aufnehmen(datei.Name, datei.Inhalt));
        Dialoge.Melden(dienste.Belege.Suchen().Count > vorher ? "Als Beleg aufgenommen." : "Dieser Beleg war schon vorhanden.");
    });

    [RelayCommand]
    private Task Foto() => Ausfuehren(async () =>
    {
        if (await dienste.Geraet.FotoAufnehmen() is { } foto) Unterseite = new BelegAnsehen(dienste, dienste.Belege.Aufnehmen($"Foto {dienste.Uhr.GetLocalNow():yyyy-MM-dd HH.mm.ss}.jpg", foto));
    });
}

/// <summary>Einzelner Beleg mit Vorschau und Angaben.</summary>
public sealed partial class BelegAnsehen : Unterseite
{
    private const int Seiten = 20;
    private readonly Buchungsdienste _d;
    private readonly Beleg _beleg;

    [ObservableProperty] private string _name;
    [ObservableProperty] private DateTime? _datum;
    [ObservableProperty] private string _notiz;
    [ObservableProperty] private IReadOnlyList<Bitmap> _bilder = [];
    [ObservableProperty] private string? _hinweis;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Erkannt))] private Belegangaben? _angaben;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(KannERechnungBuchen))] private ERechnungModell? _eRechnung;

    public BelegAnsehen(Buchungsdienste dienste, Beleg beleg) : base(dienste.Dialoge)
    {
        (_d, _beleg, _name, _datum, _notiz) = (dienste, beleg, beleg.Name, Anzeige.AlsZeit(beleg.Datum), beleg.Notiz);
        Vorschau = Laden();
        Erkennung = OhneBuchung ? Erkennen() : Task.CompletedTask;
    }

    /// <summary>Endet, wenn die Angaben aus dem Beleg gelesen sind.</summary>
    public Task Erkennung { get; }

    /// <summary>Was „Ausgabe buchen“ übernehmen wird.</summary>
    public string Erkannt => Angaben switch
    {
        null => "Der Beleg wird gelesen …",
        { Leer: true } => "",
        var a => "Erkannt: " + string.Join(", ", new[] { a.Betrag is { } b ? Anzeige.Euro(b) : "", a.Datum is { } d ? Anzeige.Datum(d) : "", a.Lieferant }.Where(t => t.Length > 0)) + ". Bitte vergleiche das beim Buchen mit dem Beleg.",
    };

    private async Task Erkennen() => Angaben = await _d.Erkennen(_beleg);

    /// <summary>Endet, wenn die Vorschau fertig geladen ist.</summary>
    public Task Vorschau { get; }

    public override string Titel => "Beleg";
    public override bool Ungespeichert => Name != _beleg.Name || Anzeige.AlsTag(Datum) != _beleg.Datum || Notiz != _beleg.Notiz;
    public bool OhneBuchung => _beleg.Buchungen.Count == 0 && !_beleg.IstRechnung && Vorher is null;
    public bool KannERechnungBuchen => OhneBuchung && !_beleg.IstRechnung && ERechnung is not null;
    public string Groesse => $"{Math.Max(1, _beleg.Groesse / 1024):N0} KB, Original unverändert gespeichert";

    private async Task Laden()
    {
        try
        {
            if (!_d.Belege.Vorhanden(_beleg)) Hinweis = "Der Beleg wird geladen …";
            var inhalt = await Task.Run(() => _d.Belege.Inhalt(_beleg));
            Hinweis = null;
            if (await Task.Run(() => _d.ERechnung(_beleg)) is { } e) ERechnung = new(e);
            if (_beleg.IstXml && ERechnung is not null) return;
            var seiten = _beleg.IstBild ? [inhalt] : _beleg.IstPdf ? await _d.Geraet.PdfAnzeigen(inhalt, Seiten) : null;
            if (seiten is null) Hinweis = _beleg.IstPdf ? "Eine PDF-Vorschau ist auf diesem System nicht möglich. Du kannst das Original speichern und in einem anderen Programm öffnen." : "Für diese Datei gibt es keine Vorschau.";
            else Bilder = await Seitenbilder(seiten);
        }
        catch (FachlicherFehler e) { Hinweis = e.Message; }
        catch (Exception) { Hinweis = "Die Vorschau ist fehlgeschlagen. Das Original lässt sich trotzdem speichern."; }
    }

    internal static Task<List<Bitmap>> Seitenbilder(IReadOnlyList<byte[]> seiten) => Task.Run(() => seiten.Select(s => Bitmap.DecodeToWidth(new MemoryStream(s), 1400)).ToList());

    [RelayCommand]
    private Task ERechnungBuchen() => Ausfuehren(() =>
    {
        if (Ungespeichert) _d.Belege.Beschreiben(_beleg.Id, Name, Anzeige.AlsTag(Datum), Notiz);
        Wechseln(_d.Neu(ERechnung!.Rechnung, _beleg with { Name = Name }));
    });

    [RelayCommand]
    private Task Speichern() => Ausfuehren(() =>
    {
        _d.Belege.Beschreiben(_beleg.Id, Name, Anzeige.AlsTag(Datum), Notiz);
        Schliessen();
    });

    [RelayCommand]
    private Task Exportieren() => Ausfuehren(async () =>
    {
        var endung = _beleg.Typ switch { "application/pdf" => ".pdf", "image/jpeg" => ".jpg", "image/png" => ".png", "image/webp" => ".webp", _ => ".xml" };
        var name = Path.HasExtension(_beleg.Name) ? _beleg.Name : _beleg.Name + endung;
        await _d.Fenster.DateiSpeichern("Original speichern", name, async ziel => await ziel.WriteAsync(await Task.Run(() => _d.Belege.Inhalt(_beleg))));
    });

    [RelayCommand]
    private Task Buchen(Buchungsart art) => Ausfuehren(() =>
    {
        if (Ungespeichert) _d.Belege.Beschreiben(_beleg.Id, Name, Anzeige.AlsTag(Datum), Notiz);
        var form = _d.Neu(art, _beleg with { Name = Name, Datum = Anzeige.AlsTag(Datum) });
        form.Vorschlagen(form.Belege[0], Angaben);
        Wechseln(form);
    });

    [RelayCommand]
    private Task Loeschen() => Ausfuehren(async () =>
    {
        if (!await Dialoge.Bestaetigen("Beleg löschen?", "Er verschwindet aus der Belegliste. Die verschlüsselte Datei bleibt liegen, damit ältere Sicherungen vollständig bleiben.", "Löschen")) return;
        _d.Belege.Loeschen(_beleg.Id);
        Schliessen();
    });
}
