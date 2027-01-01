using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnLedger.Application.Auswertungen;
using OwnLedger.Domain;
using OwnLedger.Domain.Steuern;
using OwnLedger.Presentation.Anlagen;
using OwnLedger.Presentation.Buchen;
using OwnLedger.Presentation.Grundlage;
using OwnLedger.Presentation.Navigation;
using OwnLedger.Presentation.Rechnungen;

namespace OwnLedger.Presentation.Steuern;

public enum Steueransicht { Eur, Umsatzsteuer, Zusammenfassend }

/// <param name="Formular">Zeile oder Kennzahl im amtlichen Formular, leer wenn für das Jahr nicht hinterlegt.</param>
public sealed record Steuerzeile(string Name, string Formular, string Betrag, string Zusatz, Func<Herkunft> Herkunft)
{
    /// <summary>Diesen Text liest die Vorlesefunktion des Geräts.</summary>
    public override string ToString() => Anzeige.Vorlesen(Name, Formular, Betrag, Zusatz);
}

public sealed record Steuergruppenliste(string Titel, IReadOnlyList<Steuerzeile> Zeilen);

public sealed partial class SteuernSeite(IAuswertungen auswertungen, IDatev datev, IAnlagen anlagen, Buchungsdienste buchen, Rechnungsdienste rechnungen) : Seite(buchen.Dialoge)
{
    private bool _laedt;

    public override string Titel => "Steuern";
    public override string Symbol => "M12 2 3 7v2h18V7z M5 11h2.500v7H5z M10.750 11h2.500v7h-2.500z M16.500 11H19v7h-2.500z M3 20h18v2H3z";
    public override int Reihenfolge => 50;

    public Auswahl<Steueransicht>[] Ansichten { get; } = [new(Steueransicht.Eur, "Einnahmenüberschussrechnung"), new(Steueransicht.Umsatzsteuer, "Umsatzsteuer"), new(Steueransicht.Zusammenfassend, "Zusammenfassende Meldung (EU)")];

    [ObservableProperty] private Auswahl<Steueransicht>? _ansicht;
    [ObservableProperty] private IReadOnlyList<int> _jahre = [];
    [ObservableProperty] private int _jahr;
    [ObservableProperty] private IReadOnlyList<Auswahl<Steuerzeitraum>> _zeitraeume = [];
    [ObservableProperty] private Auswahl<Steuerzeitraum>? _zeitraum;
    [ObservableProperty] private bool _dauerfrist;
    [ObservableProperty] private bool _istUmsatzsteuer;
    [ObservableProperty] private bool _mitZeitraum;
    [ObservableProperty] private IReadOnlyList<Steuergruppenliste> _gruppen = [];
    [ObservableProperty] private string _ergebnisname = "";
    [ObservableProperty] private string _ergebnis = "";
    [ObservableProperty] private string _ergebniszusatz = "";
    [ObservableProperty] private IReadOnlyList<string> _hinweise = [];
    [ObservableProperty] private string? _grenze;
    [ObservableProperty] private bool _grenzeDringend;

    public override void Laden()
    {
        _laedt = true;
        Ansicht ??= Ansichten[0];
        Jahre = auswertungen.Jahre();
        if (!Jahre.Contains(Jahr)) Jahr = buchen.Heute.Year;
        Dauerfrist = auswertungen.Einstellungen().Dauerfrist;
        ZeitraeumeBilden();
        _laedt = false;
        Rechnen();
    }

    partial void OnAnsichtChanged(Auswahl<Steueransicht>? value)
    {
        if (_laedt) return;
        _laedt = true;
        ZeitraeumeBilden();
        _laedt = false;
        Rechnen();
    }

    partial void OnZeitraumChanged(Auswahl<Steuerzeitraum>? value) => Rechnen();

    partial void OnJahrChanged(int value)
    {
        if (_laedt || value == 0) return;
        _laedt = true;
        ZeitraeumeBilden();
        _laedt = false;
        Rechnen();
    }

    partial void OnDauerfristChanged(bool value)
    {
        if (_laedt) return;
        auswertungen.Speichern(auswertungen.Einstellungen() with { Dauerfrist = value });
        Rechnen();
    }

    private void ZeitraeumeBilden()
    {
        var meldung = Ansicht?.Wert == Steueransicht.Zusammenfassend;
        // Lieferungen meldet man je nach Höhe monatlich oder vierteljährlich, deshalb steht hier beides zur Wahl.
        var art = meldung ? Voranmeldung.Vierteljaehrlich : Steuerstatus.Am(buchen.Stammdaten.Steuerstatus(), new(Jahr, 12, 31))?.Voranmeldung ?? Voranmeldung.Keine;
        var anzahl = art switch { Voranmeldung.Monatlich => 12, Voranmeldung.Vierteljaehrlich => 4, _ => 0 };
        Steuerzeitraum[] monate = meldung ? [.. Enumerable.Range(1, 12).Select(n => new Steuerzeitraum(Jahr, Voranmeldung.Monatlich, n))] : [];
        Steuerzeitraum[] alle = [.. Enumerable.Range(1, anzahl).Select(n => new Steuerzeitraum(Jahr, art, n)), .. monate, new(Jahr, Voranmeldung.Keine, 0)];
        Zeitraeume = [.. alle.Select(z => new Auswahl<Steuerzeitraum>(z, z.Name))];
        var bisher = Zeitraum?.Wert;
        // Meistens geht es um den zuletzt abgelaufenen Zeitraum.
        var vorschlag = Steuerzeitraum.Fuer(buchen.Heute, art).Davor;
        Zeitraum = Zeitraeume.FirstOrDefault(z => z.Wert == bisher) ?? Zeitraeume.FirstOrDefault(z => z.Wert == vorschlag) ?? Zeitraeume[0];
    }

    private void Rechnen()
    {
        if (_laedt || Ansicht is null || Zeitraum is null) return;
        IstUmsatzsteuer = Ansicht.Wert == Steueransicht.Umsatzsteuer;
        MitZeitraum = Ansicht.Wert != Steueransicht.Eur;
        if (IstUmsatzsteuer) UmsatzsteuerZeigen(auswertungen.Umsatzsteuer(Zeitraum.Wert));
        else if (Ansicht.Wert == Steueransicht.Zusammenfassend) MeldungZeigen(auswertungen.Zusammenfassend(Zeitraum.Wert));
        else EurZeigen(auswertungen.Eur(Jahr));
        var klein = buchen.IstKleinunternehmer(Jahr == buchen.Heute.Year ? buchen.Heute : new(Jahr, 12, 31));
        var grenze = klein ? auswertungen.Kleinunternehmergrenze(Jahr) : null;
        Grenze = grenze is null ? null : $"Umsatz {Jahr}: {Anzeige.Euro(grenze.Laufend)}. " + Grenztext(grenze);
        GrenzeDringend = grenze is { Stufe: not Grenzstufe.Ruhig };
    }

    private void EurZeigen(Eur e)
    {
        Gruppen = [.. e.Zeilen.GroupBy(z => z.Feld.Gruppe).Select(g => new Steuergruppenliste(g.Key switch { EurGruppe.Einnahmen => "Betriebseinnahmen", EurGruppe.Ausgaben => "Betriebsausgaben", _ => "Beschränkt abziehbare Ausgaben" },
            [.. g.Select(z => new Steuerzeile(z.Feld.Name, z.Feld.Stelle(e.Jahr), Anzeige.Euro(z.Betrag), z.NichtAbziehbar.Cent != 0 ? $"Nicht abziehbar: {Anzeige.Euro(z.NichtAbziehbar)}" : "",
                () => new Herkunft(buchen, rechnungen, anlagen, z.Feld.Name, [.. e.Posten.Where(p => p.Feld == z.Feld).OrderBy(p => p.Tag).Select(p => new Herkunftszeile(p.Text, Anzeige.Datum(p.Tag), Anzeige.Euro(p.Betrag), p.BuchungId, null, p.AnlageId))])))]))];
        (Ergebnisname, Ergebnis) = (e.Gewinn.Cent < 0 ? "Verlust" : "Gewinn", Anzeige.Euro(e.Gewinn));
        Ergebniszusatz = $"Einnahmen {Anzeige.Euro(e.Einnahmen)}, Ausgaben {Anzeige.Euro(e.Ausgaben)}";
        Hinweise = [.. e.Hinweise, Formulare.KenntEur(e.Jahr) ? $"Die Zeilen gelten für die Anlage EÜR {e.Jahr}." : $"Für {e.Jahr} sind keine Zeilen der Anlage EÜR hinterlegt."];
    }

    private void UmsatzsteuerZeigen(Umsatzsteuer u)
    {
        Steuerzeile zeile(UstZeile z) => new(z.Feld.Name(), z.Feld.Stelle(u.Zeitraum), Anzeige.Euro(z.Steuer ?? z.Grundlage!.Value), z is { Steuer: not null, Grundlage: { } g } ? $"Auf {g.Euro.ToString("N0", Anzeige.Deutsch)} €" : "",
            () => new Herkunft(buchen, rechnungen, anlagen, z.Feld.Name(), [.. u.Posten.Where(p => p.Feld == z.Feld).Select(p => new Herkunftszeile(p.Text, Anzeige.Datum(p.Tag),
                Anzeige.Euro(z.Grundlage is null ? p.Steuer : p.Grundlage), p.BuchungId, p.RechnungId))]));
        Steuergruppenliste[] alle =
        [
            new("Umsätze mit Steuer", [.. u.Zeilen.Where(z => z is { Feld: < UstFeld.Vorsteuer, Steuer: not null }).Select(zeile)]),
            new("Umsätze ohne Steuer (nur anzugeben)", [.. u.Zeilen.Where(z => z is { Feld: < UstFeld.Vorsteuer, Steuer: null }).Select(zeile)]),
            new("Vorsteuer", [.. u.Zeilen.Where(z => z.Feld >= UstFeld.Vorsteuer).Select(zeile)]),
        ];
        Gruppen = [.. alle.Where(g => g.Zeilen.Count > 0)];
        (Ergebnisname, Ergebnis) = u.Zahllast.Cent < 0 ? ("Erstattung", Anzeige.Euro(-u.Zahllast)) : ("Zu zahlen", Anzeige.Euro(u.Zahllast));
        Ergebniszusatz = u.Zeitraum.Art == Voranmeldung.Keine ? "Ohne die schon geleisteten Vorauszahlungen" : $"Fällig am {Anzeige.Datum(u.Zeitraum.Faellig(Dauerfrist))}. Feiertage sind nicht berücksichtigt.";
        var stelle = Formulare.Zahllast(u.Zeitraum);
        if (stelle.Length > 0) Ergebniszusatz = $"{stelle}. {Ergebniszusatz}";
        Hinweise = [.. u.Hinweise, u.Zeitraum.Art == Voranmeldung.Keine ? "Die Umsatzsteuererklärung für das Jahr ist ein eigenes Formular. Ihre Zeilen sind nicht hinterlegt." : stelle.Length > 0 ? $"Kennzahlen und Zeilen gelten für die Voranmeldung {u.Zeitraum.Jahr}." : $"Für {u.Zeitraum.Jahr} sind keine Kennzahlen hinterlegt."];
    }

    private void MeldungZeigen(ZusammenfassendeMeldung m)
    {
        Gruppen = [.. m.Zeilen.GroupBy(z => z.Leistung).Select(g => new Steuergruppenliste(g.Key ? "Sonstige Leistungen (Kennzeichen S)" : "Lieferungen (Kennzeichen L)",
            [.. g.Select(z => new Steuerzeile(z.UstId.Length > 0 ? z.UstId : "USt-IdNr. fehlt", z.Name, $"{z.Betrag.Euro.ToString("N0", Anzeige.Deutsch)} €", "",
                () => new Herkunft(buchen, rechnungen, anlagen, z.Name, [.. z.Posten.Select(p => new Herkunftszeile(p.Text, Anzeige.Datum(p.Tag), Anzeige.Euro(p.Grundlage), p.BuchungId, p.RechnungId))])))]))];
        (Ergebnisname, Ergebnis) = ("Zu melden", $"{new Geldbetrag(m.Zeilen.Sum(z => z.Betrag.Cent)).Euro.ToString("N0", Anzeige.Deutsch)} €");
        Ergebniszusatz = m.Zeilen.Count == 0 ? "In diesem Zeitraum gibt es nichts zu melden." : $"An das Bundeszentralamt für Steuern bis {Anzeige.Datum(ZusammenfassendeMeldung.Faellig(m.Zeitraum))}. Feiertage sind nicht berücksichtigt.";
        Hinweise = m.Hinweise;
    }

    internal static string Grenztext(Kleinunternehmergrenze g) => g switch
    {
        { SofortUeberschritten: true } => "Die Grenze von 100.000 € ist überschritten. Ab dem Umsatz, der sie überschritten hat, gilt die Regelbesteuerung (§ 19 Abs. 1 UStG). Trage den neuen Steuerstatus in den Stammdaten ein.",
        { VorjahrUeberschritten: true } => $"Der Umsatz {g.Jahr - 1} lag über 25.000 €. Damit gilt {g.Jahr} die Regelbesteuerung (§ 19 Abs. 1 UStG).",
        { NaechstesJahrUeberschritten: true } => $"Mehr als 25.000 €: Ab {g.Jahr + 1} gilt die Regelbesteuerung. Hast du erst {g.Jahr} angefangen, gilt sie schon jetzt. Frag im Zweifel dein Finanzamt.",
        { Stufe: Grenzstufe.Nah } => $"Du näherst dich 25.000 €. Darüber gilt ab {g.Jahr + 1} die Regelbesteuerung.",
        _ => $"Bis 25.000 € bleibst du auch {g.Jahr + 1} Kleinunternehmer.",
    };

    [RelayCommand] private void Oeffnen(Steuerzeile zeile) => Unterseite = zeile.Herkunft();

    [RelayCommand] private void Datev() => Unterseite = new DatevExportieren(datev, buchen, Jahr);

    [RelayCommand]
    private Task CsvSpeichern() => Ausfuehren(async () =>
    {
        var (name, inhalt) = Ansicht!.Wert == Steueransicht.Zusammenfassend ? ($"Zusammenfassende Meldung {Zeitraum!.Name}", auswertungen.AlsCsv(auswertungen.Zusammenfassend(Zeitraum.Wert))) : IstUmsatzsteuer ? ($"Umsatzsteuer {Zeitraum!.Name}", auswertungen.AlsCsv(auswertungen.Umsatzsteuer(Zeitraum.Wert))) : ($"EÜR {Jahr}", auswertungen.AlsCsv(auswertungen.Eur(Jahr)));
        await buchen.Fenster.DateiSpeichern("Als CSV speichern", name + ".csv", async ziel => await ziel.WriteAsync(inhalt));
    });
}

public sealed record Herkunftszeile(string Text, string Tag, string Betrag, long? BuchungId, long? RechnungId, long? AnlageId = null)
{
    /// <summary>Diesen Text liest die Vorlesefunktion des Geräts.</summary>
    public override string ToString() => Anzeige.Vorlesen(Text, Tag, Betrag);
}

/// <summary>Aus welchen Buchungen und Rechnungen sich ein Betrag zusammensetzt.</summary>
public sealed partial class Herkunft(Buchungsdienste buchen, Rechnungsdienste rechnungen, IAnlagen anlagen, string titel, IReadOnlyList<Herkunftszeile> zeilen) : Unterseite(buchen.Dialoge)
{
    [ObservableProperty] private Herkunftszeile? _gewaehlt;

    public override string Titel => "Herkunft";
    public string Name => titel;
    public IReadOnlyList<Herkunftszeile> Zeilen => zeilen;

    partial void OnGewaehltChanged(Herkunftszeile? value)
    {
        if (value is null) return;
        Gewaehlt = null;
        if (value.BuchungId is { } b) Wechseln(buchen.Oeffnen(b, this));
        else if (value.RechnungId is { } r) Wechseln(new RechnungAnsehen(rechnungen, r) { Vorher = this });
        else if (value.AnlageId is { } a) Wechseln(new AnlageBearbeiten(anlagen, buchen, anlagen.Alle().Single(x => x.Id == a)) { Vorher = this });
    }
}
