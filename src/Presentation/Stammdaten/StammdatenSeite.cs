using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnLedger.Application;
using OwnLedger.Domain;
using OwnLedger.Domain.Stammdaten;
using OwnLedger.Domain.Steuern;
using OwnLedger.Presentation.Buchen;
using OwnLedger.Presentation.Grundlage;
using OwnLedger.Presentation.Navigation;
using OwnLedger.Presentation.Rechnungen;

namespace OwnLedger.Presentation.Stammdaten;

/// <summary>Eintrag einer Liste, der beim Antippen sein Formular öffnet.</summary>
public sealed record Eintrag(string Name, string Zusatz, Func<Unterseite> Oeffnen, bool Aktiv = true)
{
    public double Deckkraft => Aktiv ? 1 : 0.55;

    /// <summary>Diesen Text liest die Vorlesefunktion des Geräts.</summary>
    public override string ToString() => Anzeige.Vorlesen(Name, Zusatz);
}

public sealed partial class StammdatenSeite(Buchungsdienste dienste, Rechnungsdienste rechnungen) : Seite(dienste.Dialoge)
{
    public override string Titel => "Stammdaten";
    public override string Symbol => "M4 21V5l8-3v5l8 3v11h-6v-5h-4v5z M7 9v2h2V9z M7 13v2h2v-2z M15 12v2h2v-2z";
    public override int Reihenfolge => 900;

    [ObservableProperty] private string _unternehmen = "";
    [ObservableProperty] private IReadOnlyList<Eintrag> _status = [];
    [ObservableProperty] private IReadOnlyList<Eintrag> _konten = [];
    [ObservableProperty] private IReadOnlyList<Eintrag> _bereiche = [];
    [ObservableProperty] private IReadOnlyList<Eintrag> _einnahmen = [];
    [ObservableProperty] private IReadOnlyList<Eintrag> _ausgaben = [];

    public override void Laden()
    {
        var s = dienste.Stammdaten;
        var u = s.Unternehmen();
        Unternehmen = u.Name.Length == 0 ? "Noch nicht ausgefüllt. Diese Angaben stehen auf deinen Rechnungen." : string.Join("\n", new[] { u.Name, u.Inhaber, u.Strasse, $"{u.Plz} {u.Ort}".Trim() }.Where(t => t.Length > 0).Distinct());
        Status = [.. s.Steuerstatus().Select(t => new Eintrag(t.Besteuerung.Name(), "Ab " + Anzeige.Datum(t.Ab) + (t.Besteuerung == Besteuerung.Regelbesteuerung ? $", {(t.Versteuerung == Versteuerungsart.Ist ? "Ist" : "Soll")}-Versteuerung, {t.Voranmeldung.Name()}" : ""), () => new SteuerstatusBearbeiten(dienste, t, false)))];
        Konten = [.. s.Kontostaende().Select(k => new Eintrag(k.Konto.Name, Anzeige.Euro(k.Saldo), () => new GeldkontoBearbeiten(dienste, k.Konto), k.Konto.Aktiv))];
        Bereiche = [.. s.Bereiche().Select(b => new Eintrag(b.Name, b.Aktiv ? "" : "Stillgelegt", () => new BereichBearbeiten(dienste, b), b.Aktiv))];
        var kategorien = s.Kategorien();
        IReadOnlyList<Eintrag> liste(Buchungsrichtung r) => [.. kategorien.Where(k => k.Richtung == r).Select(k => new Eintrag(k.Name, (k.Aktiv ? "" : "Stillgelegt, ") + k.Posten.Name() + (k.AbzugProzent < 100 ? $", {k.AbzugProzent} % abziehbar" : ""), () => new KategorieBearbeiten(dienste, k), k.Aktiv))];
        (Einnahmen, Ausgaben) = (liste(Buchungsrichtung.Einnahme), liste(Buchungsrichtung.Ausgabe));
    }

    [RelayCommand] private void Oeffnen(Eintrag eintrag) => Unterseite = eintrag.Oeffnen();
    [RelayCommand] private void UnternehmenBearbeiten() => Unterseite = new UnternehmenBearbeiten(dienste);
    [RelayCommand] private void Rechnungseinstellungen() => Unterseite = new RechnungseinstellungenBearbeiten(rechnungen);
    [RelayCommand] private void NeuerStatus() => Unterseite = new SteuerstatusBearbeiten(dienste, dienste.Stammdaten.Steuerstatus().LastOrDefault() ?? new(new(dienste.Heute.Year, 1, 1), Besteuerung.Kleinunternehmer, Versteuerungsart.Ist, Voranmeldung.Keine), true);
    [RelayCommand] private void NeuesKonto() => Unterseite = new GeldkontoBearbeiten(dienste, new(0, "", Geldkontoart.Bank, "", default, new(dienste.Heute.Year, 1, 1)));
    [RelayCommand] private void NeuerBereich() => Unterseite = new BereichBearbeiten(dienste, new(0, ""));
    [RelayCommand] private void NeueKategorie(Buchungsrichtung richtung) => Unterseite = new KategorieBearbeiten(dienste, new(0, "", richtung, richtung == Buchungsrichtung.Einnahme ? EurPosten.Betriebseinnahmen : EurPosten.Uebrige));
}

public sealed partial class UnternehmenBearbeiten : Unterseite
{
    private readonly Buchungsdienste _d;
    private readonly Unternehmen _original;

    [ObservableProperty] private string _name;
    [ObservableProperty] private string _inhaber;
    [ObservableProperty] private string _strasse;
    [ObservableProperty] private string _plz;
    [ObservableProperty] private string _ort;
    [ObservableProperty] private string _steuernummer;
    [ObservableProperty] private string _ustId;
    [ObservableProperty] private string _email;
    [ObservableProperty] private string _telefon;
    [ObservableProperty] private string _iban;
    [ObservableProperty] private string _bic;
    [ObservableProperty] private string _bank;

    public UnternehmenBearbeiten(Buchungsdienste dienste) : base(dienste.Dialoge)
    {
        _d = dienste;
        var u = _original = dienste.Stammdaten.Unternehmen();
        (_name, _inhaber, _strasse, _plz, _ort, _steuernummer) = (u.Name, u.Inhaber, u.Strasse, u.Plz, u.Ort, u.Steuernummer);
        (_ustId, _email, _telefon, _iban, _bic, _bank) = (u.UstId, u.Email, u.Telefon, Pruefziffern.IbanLesbar(u.Iban), u.Bic, u.Bank);
    }

    public override string Titel => "Unternehmen";
    public override bool Ungespeichert => Lesen() != _original;

    private Unternehmen Lesen() => new(Name.Trim(), Inhaber.Trim(), Strasse.Trim(), Plz.Trim(), Ort.Trim(), Steuernummer.Trim(), UstId.Trim(), Email.Trim(), Telefon.Trim(), Pruefziffern.OhneLeerzeichen(Iban), Bic.Trim(), Bank.Trim());

    [RelayCommand] private Task Speichern() => Ausfuehren(() => { _d.Stammdaten.Speichern(Lesen()); Schliessen(); });
}

public sealed partial class SteuerstatusBearbeiten : Unterseite
{
    private readonly Buchungsdienste _d;
    private readonly Steuerstatus _original;
    private readonly bool _neu;

    [ObservableProperty] private DateTime? _ab;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IstRegel))] private Auswahl<Besteuerung> _besteuerung;
    [ObservableProperty] private Auswahl<Versteuerungsart> _versteuerung;
    [ObservableProperty] private Auswahl<Voranmeldung> _voranmeldung;

    public SteuerstatusBearbeiten(Buchungsdienste dienste, Steuerstatus status, bool neu) : base(dienste.Dialoge)
    {
        (_d, _original, _neu) = (dienste, status, neu);
        _ab = Anzeige.AlsZeit(neu && dienste.Stammdaten.Steuerstatus().Count > 0 ? new DateOnly(dienste.Heute.Year + 1, 1, 1) : status.Ab);
        _besteuerung = Besteuerungen.First(b => b.Wert == status.Besteuerung);
        _versteuerung = Versteuerungen.First(b => b.Wert == status.Versteuerung);
        _voranmeldung = Voranmeldungen.First(b => b.Wert == status.Voranmeldung);
    }

    public override string Titel => "Steuerstatus";
    public bool IstRegel => Besteuerung.Wert == Domain.Steuern.Besteuerung.Regelbesteuerung;
    public bool KannLoeschen => !_neu && _d.Stammdaten.Steuerstatus().Count > 1;
    public Auswahl<Besteuerung>[] Besteuerungen { get; } = [.. Enum.GetValues<Besteuerung>().Select(b => new Auswahl<Besteuerung>(b, b.Name()))];
    public Auswahl<Versteuerungsart>[] Versteuerungen { get; } = [.. Enum.GetValues<Versteuerungsart>().Select(b => new Auswahl<Versteuerungsart>(b, b.Name()))];
    public Auswahl<Voranmeldung>[] Voranmeldungen { get; } = [.. Enum.GetValues<Voranmeldung>().Select(b => new Auswahl<Voranmeldung>(b, b.Name()))];

    [RelayCommand]
    private Task Speichern() => Ausfuehren(() =>
    {
        var ab = Anzeige.AlsTag(Ab) ?? throw new FachlicherFehler("Bitte gib ein, ab wann der Status gilt.");
        if (ab != _original.Ab || _neu)
            if (_d.Stammdaten.Steuerstatus().Any(s => s.Ab == ab)) throw new FachlicherFehler("Für diesen Tag gibt es schon einen Eintrag.");
        _d.Stammdaten.Speichern(new Steuerstatus(ab, Besteuerung.Wert, Versteuerung.Wert, IstRegel ? Voranmeldung.Wert : Domain.Steuern.Voranmeldung.Keine));
        if (!_neu && ab != _original.Ab) _d.Stammdaten.SteuerstatusLoeschen(_original.Ab);
        Schliessen();
    });

    [RelayCommand]
    private Task Loeschen() => Ausfuehren(async () =>
    {
        if (!await Dialoge.Bestaetigen("Steuerstatus löschen?", "Für diesen Zeitraum gilt dann wieder der Eintrag davor.", "Löschen")) return;
        _d.Stammdaten.SteuerstatusLoeschen(_original.Ab);
        Schliessen();
    });
}

public sealed partial class GeldkontoBearbeiten : Unterseite
{
    private readonly Buchungsdienste _d;
    private readonly Geldkonto _original;

    [ObservableProperty] private string _name;
    [ObservableProperty] private Auswahl<Geldkontoart> _art;
    [ObservableProperty] private string _iban;
    [ObservableProperty] private string _anfangsbestand;
    [ObservableProperty] private DateTime? _anfangAm;
    [ObservableProperty] private bool _aktiv;

    public GeldkontoBearbeiten(Buchungsdienste dienste, Geldkonto k) : base(dienste.Dialoge)
    {
        (_d, _original, _name, _iban, _aktiv) = (dienste, k, k.Name, Pruefziffern.IbanLesbar(k.Iban), k.Aktiv);
        (_anfangsbestand, _anfangAm, _art) = (Anzeige.Eingabe(k.Anfangsbestand), Anzeige.AlsZeit(k.AnfangAm), Arten.First(a => a.Wert == k.Art));
    }

    public override string Titel => "Geldkonto";
    public bool KannEntfernen => _original.Id != 0;
    public Auswahl<Geldkontoart>[] Arten { get; } = [.. Enum.GetValues<Geldkontoart>().Select(a => new Auswahl<Geldkontoart>(a, a.Name()))];

    [RelayCommand]
    private Task Speichern() => Ausfuehren(() =>
    {
        _d.Stammdaten.Speichern(new Geldkonto(_original.Id, Name, Art.Wert, Iban, Anzeige.BetragLesen(Anfangsbestand) ?? throw new FachlicherFehler("Bitte gib den Anfangsbestand so ein: 1.234,56"),
            Anzeige.AlsTag(AnfangAm) ?? throw new FachlicherFehler("Bitte gib das Datum des Anfangsbestands ein."), Aktiv));
        Schliessen();
    });

    [RelayCommand]
    private Task Entfernen() => Ausfuehren(async () =>
    {
        if (!await Dialoge.Bestaetigen("Geldkonto entfernen?", "Gibt es schon Buchungen darauf, wird es nur stillgelegt.", "Entfernen")) return;
        Dialoge.Melden(_d.Stammdaten.Entfernen(_original) ? "Geldkonto gelöscht." : "Das Geldkonto hat Buchungen und ist jetzt stillgelegt.");
        Schliessen();
    });
}

public sealed partial class BereichBearbeiten : Unterseite
{
    private readonly Buchungsdienste _d;
    private readonly Geschaeftsbereich _original;

    [ObservableProperty] private string _name;
    [ObservableProperty] private bool _aktiv;

    public BereichBearbeiten(Buchungsdienste dienste, Geschaeftsbereich b) : base(dienste.Dialoge) => (_d, _original, _name, _aktiv) = (dienste, b, b.Name, b.Aktiv);

    public override string Titel => "Geschäftsbereich";
    public bool KannEntfernen => _original.Id != 0;

    [RelayCommand] private Task Speichern() => Ausfuehren(() => { _d.Stammdaten.Speichern(new Geschaeftsbereich(_original.Id, Name, Aktiv)); Schliessen(); });

    [RelayCommand]
    private Task Entfernen() => Ausfuehren(() =>
    {
        Dialoge.Melden(_d.Stammdaten.Entfernen(_original) ? "Bereich gelöscht." : "Der Bereich wird noch gebraucht und ist jetzt stillgelegt.");
        Schliessen();
    });
}

public sealed partial class KategorieBearbeiten : Unterseite
{
    private readonly Buchungsdienste _d;
    private readonly Kategorie _original;

    [ObservableProperty] private string _name;
    [ObservableProperty] private Auswahl<EurPosten> _posten;
    [ObservableProperty] private Auswahl<Steuerfall> _steuerfall;
    [ObservableProperty] private string _satz;
    [ObservableProperty] private string _abzug;
    [ObservableProperty] private bool _vorsteuer;
    [ObservableProperty] private bool _aktiv;

    public KategorieBearbeiten(Buchungsdienste dienste, Kategorie k) : base(dienste.Dialoge)
    {
        (_d, _original, _name, _vorsteuer, _aktiv) = (dienste, k, k.Name, k.Vorsteuer, k.Aktiv);
        PostenAuswahl = [.. Enum.GetValues<EurPosten>().Where(p => p <= EurPosten.UmsatzsteuerErstattung == IstEinnahme).Select(p => new Auswahl<EurPosten>(p, p.Name()))];
        Steuerfaelle = [.. Enum.GetValues<Steuerfall>().Where(f => IstEinnahme ? f.ErlaubtBeiEinnahme() : f.ErlaubtBeiAusgabe()).Select(f => new Auswahl<Steuerfall>(f, f.Name(IstEinnahme)))];
        (_posten, _steuerfall, _satz, _abzug) = (PostenAuswahl.First(p => p.Wert == k.Posten), Steuerfaelle.First(f => f.Wert == k.Steuerfall), Anzeige.Prozent(k.Satz), k.AbzugProzent.ToString(Anzeige.Deutsch));
    }

    public override string Titel => IstEinnahme ? "Einnahmekategorie" : "Ausgabenkategorie";
    public bool IstEinnahme => _original.Richtung == Buchungsrichtung.Einnahme;
    public bool KannEntfernen => _original.Id != 0;
    public IReadOnlyList<Auswahl<EurPosten>> PostenAuswahl { get; }
    public IReadOnlyList<Auswahl<Steuerfall>> Steuerfaelle { get; }

    [RelayCommand]
    private Task Speichern() => Ausfuehren(() =>
    {
        _d.Stammdaten.Speichern(new Kategorie(_original.Id, Name, _original.Richtung, Posten.Wert, Steuerfall.Wert, Anzeige.ZahlLesen(Satz) ?? throw new FachlicherFehler("Bitte gib den Steuersatz als Zahl ein."),
            int.TryParse(Abzug, out var abzug) ? abzug : throw new FachlicherFehler("Bitte gib den abziehbaren Anteil als ganze Zahl ein."), Vorsteuer, Aktiv));
        Schliessen();
    });

    [RelayCommand]
    private Task Entfernen() => Ausfuehren(async () =>
    {
        if (!await Dialoge.Bestaetigen("Kategorie entfernen?", "Wird sie schon benutzt, wird sie nur stillgelegt und nicht mehr angeboten.", "Entfernen")) return;
        Dialoge.Melden(_d.Stammdaten.Entfernen(_original) ? "Kategorie gelöscht." : "Die Kategorie wird noch gebraucht und ist jetzt stillgelegt.");
        Schliessen();
    });
}
