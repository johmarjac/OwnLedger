using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnLedger.Application.Rechnungen;
using OwnLedger.Domain.Rechnungen;
using OwnLedger.Presentation.Grundlage;
using OwnLedger.Presentation.Navigation;

namespace OwnLedger.Presentation.Rechnungen;

public sealed record Angebotszeile(Angebotsstand Stand, DateOnly Heute)
{
    private Rechnung A => Stand.Angebot;
    public string Titel => Stand.Kunde.Length > 0 ? Stand.Kunde : "Ohne Kunde";
    public string Zusatz => $"{A.Nummer ?? "Entwurf"}  gültig bis {Anzeige.Datum(A.GueltigBis!.Value)}";
    public string Betrag => Anzeige.Euro(A.Brutto);
    public string Status => Stand.Status(Heute).Name();
    public bool Dringend => Stand.Status(Heute) == Angebotsstatus.Abgelaufen;

    /// <summary>Diesen Text liest die Vorlesefunktion des Geräts.</summary>
    public override string ToString() => Anzeige.Vorlesen(Titel, Zusatz, Betrag, Status);
}

public sealed partial class Angebotsliste(Rechnungsdienste dienste) : Unterseite(dienste.Buchen.Dialoge)
{
    [ObservableProperty] private string _suche = "";
    [ObservableProperty] private IReadOnlyList<Angebotszeile> _zeilen = [];
    [ObservableProperty] private Angebotszeile? _gewaehlt;
    [ObservableProperty] private bool _leer;

    public override string Titel => "Angebote";

    public override void Angezeigt()
    {
        Zeilen = [.. dienste.Angebote.Alle()
            .Where(a => $"{a.Kunde} {a.Angebot.Nummer} {Anzeige.Euro(a.Angebot.Brutto)} {string.Join(' ', a.Angebot.Posten.Select(p => p.Text))}".Contains(Suche.Trim(), StringComparison.CurrentCultureIgnoreCase))
            .Select(a => new Angebotszeile(a, dienste.Buchen.Heute))];
        Leer = Zeilen.Count == 0;
    }

    partial void OnSucheChanged(string value) => Angezeigt();

    partial void OnGewaehltChanged(Angebotszeile? value)
    {
        if (value is null) return;
        var a = value.Stand.Angebot;
        Wechseln(a.Fest ? new AngebotAnsehen(dienste, a.Id) { Vorher = this } : new RechnungBearbeiten(dienste, a) { Vorher = this });
        Gewaehlt = null;
    }

    [RelayCommand] private void Neu() => Wechseln(new RechnungBearbeiten(dienste, dienste.Leer() with { GueltigBis = dienste.Buchen.Heute.AddDays(30) }) { Vorher = this });
}

/// <summary>Ausgestelltes Angebot.</summary>
public sealed partial class AngebotAnsehen : Unterseite
{
    private readonly Rechnungsdienste _d;
    private readonly long _id;
    private Angebotsstand _stand;

    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _kannInRechnung;
    [ObservableProperty] private bool _kannAblehnen;
    [ObservableProperty] private bool _istAbgelehnt;
    [ObservableProperty] private bool _hatRechnung;
    [ObservableProperty] private IReadOnlyList<Bitmap> _bilder = [];

    public AngebotAnsehen(Rechnungsdienste dienste, long id) : base(dienste.Buchen.Dialoge)
    {
        (_d, _id, _stand) = (dienste, id, dienste.Angebote.Lesen(id));
        Dokument = BilderLaden();
    }

    /// <summary>Endet, wenn die Vorschau fertig geladen ist.</summary>
    public Task Dokument { get; }

    private Rechnung A => _stand.Angebot;
    public override string Titel => A.Nummer!;
    public string Kunde => _stand.Kunde;
    public string Angaben => $"Angebot vom {Anzeige.Datum(A.Datum)}, gültig bis {Anzeige.Datum(A.GueltigBis!.Value)}";
    public string Gesamt => $"Gesamt {Anzeige.Euro(A.Brutto)}";

    public override void Angezeigt()
    {
        _stand = _d.Angebote.Lesen(_id);
        var status = _stand.Status(_d.Buchen.Heute);
        Status = status.Name();
        HatRechnung = _stand.RechnungId is not null;
        KannInRechnung = !HatRechnung;
        IstAbgelehnt = status == Angebotsstatus.Abgelehnt;
        KannAblehnen = !HatRechnung && !IstAbgelehnt;
    }

    private async Task BilderLaden() => Bilder = await _d.Seitenbilder(() => _d.Angebote.Dokument(_id));

    [RelayCommand]
    private Task InRechnung() => Ausfuehren(() =>
    {
        _d.Angebote.InRechnung(_id, _d.Buchen.Heute);
        RechnungOeffnen();
    });

    [RelayCommand]
    private void RechnungOeffnen()
    {
        var r = _d.Rechnungen.Lesen(_d.Angebote.Lesen(_id).RechnungId!.Value).Rechnung;
        Wechseln(r.Fest ? new RechnungAnsehen(_d, r.Id) { Vorher = this } : new RechnungBearbeiten(_d, r) { Vorher = this });
    }

    [RelayCommand] private Task Ablehnen() => Antwort(Angebotsstatus.Abgelehnt);
    [RelayCommand] private Task WiederOffen() => Antwort(null);

    private Task Antwort(Angebotsstatus? antwort) => Ausfuehren(() => { _d.Angebote.Beantworten(_id, antwort); Angezeigt(); });

    [RelayCommand]
    private Task PdfSpeichern() => Ausfuehren(async () => { await _d.Buchen.Fenster.DateiSpeichern("Angebot speichern", $"Angebot {A.Nummer}.pdf", async ziel => await ziel.WriteAsync(await Task.Run(() => _d.Angebote.Dokument(_id)))); });

    [RelayCommand]
    private void Kopieren()
    {
        var heute = _d.Buchen.Heute;
        Wechseln(new RechnungBearbeiten(_d, A with { Id = 0, Datum = heute, GueltigBis = heute.AddDays(30), Nummer = null, Fest = false, Aussteller = null, Empfaenger = null }) { Vorher = Vorher });
    }
}
