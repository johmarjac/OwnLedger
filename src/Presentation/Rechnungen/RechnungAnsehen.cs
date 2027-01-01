using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnLedger.Application;
using OwnLedger.Application.Rechnungen;
using OwnLedger.Domain;
using OwnLedger.Domain.Rechnungen;
using OwnLedger.Presentation.Buchen;
using OwnLedger.Presentation.Grundlage;
using OwnLedger.Presentation.Navigation;

namespace OwnLedger.Presentation.Rechnungen;

public sealed record Zahlungszeile(string Text, string Betrag);
public sealed record Mahnungszeile(Mahnung Mahnung)
{
    public string Text => $"{Mahnung.Titel} vom {Anzeige.Datum(Mahnung.Datum)}, {Anzeige.Euro(Mahnung.Summe)}, Frist {Anzeige.Datum(Mahnung.Frist)}";
}

/// <summary>Ausgestellte Rechnung mit Zahlungen und Dokumenten.</summary>
public sealed partial class RechnungAnsehen : Unterseite
{
    private readonly Rechnungsdienste _d;
    private readonly long _id;
    private Rechnungsstand _stand;

    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _betraege = "";
    [ObservableProperty] private IReadOnlyList<Zahlungszeile> _zahlungen = [];
    [ObservableProperty] private bool _kannZahlen;
    [ObservableProperty] private bool _kannZurueckzahlen;
    [ObservableProperty] private bool _kannStornieren;
    [ObservableProperty] private bool _kannMahnen;
    [ObservableProperty] private IReadOnlyList<Mahnungszeile> _mahnungen = [];
    [ObservableProperty] private IReadOnlyList<Bitmap> _bilder = [];

    public RechnungAnsehen(Rechnungsdienste dienste, long id) : base(dienste.Buchen.Dialoge)
    {
        (_d, _id) = (dienste, id);
        _stand = dienste.Rechnungen.Lesen(id);
        Dokument = BilderLaden();
    }

    /// <summary>Endet, wenn die Vorschau fertig geladen ist.</summary>
    public Task Dokument { get; }

    private Rechnung R => _stand.Rechnung;
    public override string Titel => $"{(R.IstStorno ? "Stornorechnung" : "Rechnung")} {R.Nummer}";
    public string Kunde => _stand.Kunde;
    public string Angaben => $"Vom {Anzeige.Datum(R.Datum)}" + (R.IstStorno ? $", hebt {R.StornoNummer} auf" : $", fällig am {Anzeige.Datum(R.Faellig)}");

    public override void Angezeigt()
    {
        _stand = _d.Rechnungen.Lesen(_id);
        Status = R.IstStorno ? "" : _stand.Status(_d.Buchen.Heute).Name();
        var offen = _stand.Offen.Cent;
        Betraege = $"Gesamt {Anzeige.Euro(R.Brutto)}" + (_stand.Ausgebucht.Cent != 0 ? $"\nAusgebucht am {Anzeige.Datum(_stand.AusgebuchtAm!.Value)}: {Anzeige.Euro(_stand.Ausgebucht)}" : "")
            + (offen > 0 ? $"\nNoch offen {Anzeige.Euro(_stand.Offen)}" : offen < 0 ? $"\nZurückzuzahlen {Anzeige.Euro(-_stand.Offen)}" : "");
        Zahlungen = [.. _d.Rechnungen.Zahlungen(_id).Select(b => new Zahlungszeile($"{Anzeige.Datum(b.Datum!.Value)}{(b.StornoVon is not null ? " Storno" : "")}", Anzeige.Euro(b.Betrag)))];
        KannZahlen = offen > 0 && _stand.StorniertDurch is null;
        KannZurueckzahlen = offen < 0;
        KannMahnen = KannZahlen && R.Faellig < _d.Buchen.Heute;
        Mahnungen = [.. _d.Mahnungen.Zu(_id).Select(m => new Mahnungszeile(m))];
        KannStornieren = !R.IstStorno && _stand.StorniertDurch is null;
    }

    private async Task BilderLaden() => Bilder = await _d.Seitenbilder(() => _d.Rechnungen.Dokument(_id));

    [RelayCommand] private void Zahlung() => Wechseln(new ZahlungErfassen(_d, _id, _stand.Offen) { Vorher = this });

    [RelayCommand] private void Mahnen() => Wechseln(new MahnungSchreiben(_d, _d.Mahnungen.Vorlage(_id, _d.Buchen.Heute)) { Vorher = this });

    [RelayCommand]
    private Task MahnungSpeichern(Mahnungszeile zeile) => Ausfuehren(async () =>
    {
        await _d.Buchen.Fenster.DateiSpeichern("Mahnung speichern", $"{zeile.Mahnung.Titel} {R.Nummer}.pdf", async ziel => await ziel.WriteAsync(await Task.Run(() => _d.Mahnungen.Dokument(zeile.Mahnung.Id))));
    });

    [RelayCommand]
    private Task ZahlungKorrigieren() => Ausfuehren(async () =>
    {
        var alle = _d.Rechnungen.Zahlungen(_id).Where(b => b is { StornoVon: null, StorniertDurch: null }).ToList();
        if (await Dialoge.Waehlen("Zahlung entfernen", "Welche Zahlung war falsch?", [.. alle.Select(b => $"{Anzeige.Datum(b.Datum!.Value)}  {Anzeige.Euro(b.Betrag)}")]) is not { } wahl) return;
        if (alle[wahl].Fest) _d.Buchen.Buchungen.Stornieren(alle[wahl].Id);
        else _d.Buchen.Buchungen.Loeschen(alle[wahl].Id);
        Angezeigt();
    });

    [RelayCommand]
    private Task Ausbuchen() => Ausfuehren(async () =>
    {
        if (!await Dialoge.Bestaetigen("Rest ausbuchen?", $"Du verzichtest auf {Anzeige.Euro(_stand.Offen)}, zum Beispiel wegen Skonto oder weil nichts mehr kommt. Die Rechnung gilt dann als erledigt.", "Ausbuchen")) return;
        _d.Rechnungen.Ausbuchen(_id, _d.Buchen.Heute < R.Datum ? R.Datum : _d.Buchen.Heute);
        Angezeigt();
    });

    [RelayCommand]
    private Task PdfSpeichern() => Ausfuehren(async () => { await _d.Buchen.Fenster.DateiSpeichern("Rechnung speichern", $"{Titel}.pdf", async ziel => await ziel.WriteAsync(await Task.Run(() => _d.Rechnungen.Dokument(_id)))); });

    [RelayCommand]
    private Task XRechnungSpeichern() => Ausfuehren(async () =>
    {
        var xml = _d.Rechnungen.XRechnung(_id);
        await _d.Buchen.Fenster.DateiSpeichern("XRechnung speichern", $"XRechnung {R.Nummer}.xml", async ziel => await ziel.WriteAsync(xml));
    });

    [RelayCommand]
    private Task Stornieren() => Ausfuehren(async () =>
    {
        if (!await Dialoge.Bestaetigen("Rechnung stornieren?", "Es entsteht eine Stornorechnung mit eigener Nummer, die du deinem Kunden schickst. Beide bleiben dauerhaft gespeichert.", "Stornieren")) return;
        var storno = _d.Rechnungen.Stornieren(_id, _d.Buchen.Heute < R.Datum ? R.Datum : _d.Buchen.Heute);
        Wechseln(new RechnungAnsehen(_d, storno));
    });

    [RelayCommand]
    private void Kopieren()
    {
        var heute = _d.Buchen.Heute;
        Wechseln(new RechnungBearbeiten(_d, R with { Id = 0, Datum = heute, LeistungVon = heute, LeistungBis = null, Nummer = null, Fest = false, Aussteller = null, Empfaenger = null }));
    }
}

public sealed partial class ZahlungErfassen : Unterseite
{
    private readonly Rechnungsdienste _d;
    private readonly long _id;
    private readonly bool _zurueck;

    [ObservableProperty] private DateTime? _datum;
    [ObservableProperty] private string _betrag;
    [ObservableProperty] private Auswahl<long>? _konto;

    public ZahlungErfassen(Rechnungsdienste dienste, long id, Geldbetrag offen) : base(dienste.Buchen.Dialoge)
    {
        (_d, _id, _zurueck) = (dienste, id, offen.Cent < 0);
        (_datum, _betrag) = (Anzeige.AlsZeit(dienste.Buchen.Heute), Anzeige.Eingabe(_zurueck ? -offen : offen));
        Konten = [.. dienste.Buchen.Stammdaten.Geldkonten().Where(k => k.Aktiv).Select(k => new Auswahl<long>(k.Id, k.Name))];
        _konto = Konten.FirstOrDefault();
    }

    public override string Titel => _zurueck ? "Rückzahlung" : "Zahlung erfassen";
    public string Kontofeld => _zurueck ? "Gezahlt von" : "Eingegangen auf";
    public IReadOnlyList<Auswahl<long>> Konten { get; }

    [RelayCommand]
    private Task Speichern() => Ausfuehren(() =>
    {
        var betrag = Anzeige.BetragLesen(Betrag) is { Cent: > 0 } b ? b : throw new FachlicherFehler("Bitte gib den Betrag so ein: 1.234,56");
        _d.Rechnungen.Zahlung(_id, Anzeige.AlsTag(Datum) ?? throw new FachlicherFehler("Bitte gib ein Datum ein."), _zurueck ? -betrag : betrag, (Konto ?? throw new FachlicherFehler("Lege zuerst in den Stammdaten ein Geldkonto an.")).Wert);
        Schliessen();
    });
}
