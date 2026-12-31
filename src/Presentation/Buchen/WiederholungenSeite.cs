using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnLedger.Domain.Buchen;
using OwnLedger.Presentation.Grundlage;
using OwnLedger.Presentation.Navigation;

namespace OwnLedger.Presentation.Buchen;

public sealed record Wiederholungszeile(long Id, string Text, string Betrag, string Termin, bool Faellig, bool Beendet);

/// <summary>Regelmäßige Buchungen mit ihren nächsten Terminen.</summary>
public sealed partial class WiederholungenSeite : Unterseite
{
    private readonly Buchungsdienste _d;

    [ObservableProperty] private IReadOnlyList<Wiederholungszeile> _zeilen = [];
    [ObservableProperty] private bool _leer;

    public WiederholungenSeite(Buchungsdienste dienste) : base(dienste.Dialoge)
    {
        _d = dienste;
        Laden();
    }

    public override string Titel => "Wiederholungen";

    private void Laden()
    {
        Zeilen = [.. _d.Buchungen.Wiederholungen().Select(w => new Wiederholungszeile(w.Id, w.Vorlage.Text, $"{w.Vorlage.Art.Name()} {Anzeige.Euro(w.Vorlage.Betrag)}",
            w.Beendet ? "Beendet" : $"{w.Rhythmus.Name()}, nächster Termin {Anzeige.Datum(w.NaechsterTermin)}", w.Faellig(_d.Heute).Any(), w.Beendet))];
        Leer = Zeilen.Count == 0;
    }

    [RelayCommand] private Task Buchen(Wiederholungszeile z) => Ausfuehren(() => { _d.Buchungen.TerminBuchen(z.Id); Laden(); Dialoge.Melden("Gebucht."); });
    [RelayCommand] private Task Ueberspringen(Wiederholungszeile z) => Ausfuehren(() => { _d.Buchungen.TerminUeberspringen(z.Id); Laden(); });

    [RelayCommand]
    private Task Loeschen(Wiederholungszeile z) => Ausfuehren(async () =>
    {
        if (!await Dialoge.Bestaetigen("Wiederholung löschen?", $"„{z.Text}“ wird nicht mehr vorgeschlagen. Bereits gebuchte Termine bleiben.", "Löschen")) return;
        _d.Buchungen.WiederholungLoeschen(z.Id);
        Laden();
    });
}
