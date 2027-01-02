using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnLedger.Application;
using OwnLedger.Application.Auswertungen;
using OwnLedger.Application.Tresor;
using OwnLedger.Presentation.Grundlage;
using OwnLedger.Presentation.Navigation;

namespace OwnLedger.Presentation.Einstellungen;

public sealed record Sicherungszeile(string Datei, string Zeit, string Anlass, string Groesse);

public sealed partial class Modulschalter(IModul modul, Modulverwaltung verwaltung) : ObservableObject
{
    public string Name => modul.Name;
    public bool Schaltbar => !modul.IstKern;

    public bool Aktiv
    {
        get => verwaltung.IstAktiv(modul.Id);
        set
        {
            if (value == Aktiv) return;
            verwaltung.Schalten(modul.Id, value);
            OnPropertyChanged();
        }
    }
}

public sealed partial class EinstellungenSeite(
    Designwahl designwahl, Autosperre autosperre, ITresordienst tresor, IAenderungsprotokoll protokoll, IDatenbank datenbank,
    IGeraet geraet, IFensterdienst fenster, Modulverwaltung module, Abgleichsteuerung abgleich, IVollexport vollexport, IEnumerable<ICloudkonto> cloudkonten, Fehlerprotokoll fehlerprotokoll, Updatesteuerung updates, Belegsteuerung belege, IDialoge dialoge) : Seite(dialoge)
{
    public override string Titel => "Einstellungen";
    public override string Symbol => "M3 6h10v2H3z M17 6h4v2h-4z M14 4h2v6h-2z M3 16h4v2H3z M11 16h10v2H11z M8 14h2v6H8z";
    public override int Reihenfolge => 1000;

    public Auswahl<Design>[] Designs { get; } = [new(Einstellungen.Design.System, "Wie im System"), new(Einstellungen.Design.Hell, "Hell"), new(Einstellungen.Design.Dunkel, "Dunkel")];
    public Auswahl<int>[] Sperrzeiten { get; } = [new(1, "Nach 1 Minute"), new(5, "Nach 5 Minuten"), new(15, "Nach 15 Minuten"), new(60, "Nach 1 Stunde"), new(0, "Nie")];

    [ObservableProperty] private string _tresorname = "";
    [ObservableProperty] private bool _biometrieMoeglich;
    [ObservableProperty] private string? _biometrieHinweis;
    [ObservableProperty] private bool _hatSpeicherort;
    /// <summary>Anbieter, mit dem dieser Tresor synchronisiert. Null bei einem Ordner.</summary>
    [ObservableProperty] private ICloudkonto? _cloud;
    [ObservableProperty] private bool _brauchtAnmeldung;
    [ObservableProperty] private string _verbundenMit = "";
    [ObservableProperty] private string _letzterAbgleich = "";
    [ObservableProperty] private IReadOnlyList<Sicherungszeile> _sicherungen = [];
    [ObservableProperty] private IReadOnlyList<Modulschalter> _module = [];

    public string Version { get; } = Programmversion.Voll + ", freie Software unter GPLv3. Ohne Gewähr, die Steuerlogik ist noch nicht fachkundig geprüft.";

    public Auswahl<Design> Design
    {
        get => Designs.First(d => d.Wert == designwahl.Aktuell);
        set { if (value is not null && value.Wert != designwahl.Aktuell) Setzen(() => designwahl.Aktuell = value.Wert); }
    }

    public Auswahl<int> Sperrzeit
    {
        get => Sperrzeiten.FirstOrDefault(s => s.Wert == autosperre.Minuten) ?? Sperrzeiten[1];
        set { if (value is not null && value.Wert != autosperre.Minuten) Setzen(() => autosperre.Minuten = value.Wert); }
    }

    public Updatesteuerung Updates => updates;

    public Belegsteuerung Belege => belege;

    public Auswahl<int>[] Belegzeiten { get; } = [new(0, "Alle behalten"), new(1, "Nach 1 Tag freigeben"), new(7, "Nach 7 Tagen freigeben"), new(30, "Nach 30 Tagen freigeben"), new(90, "Nach 90 Tagen freigeben"), new(365, "Nach 1 Jahr freigeben")];

    public Auswahl<int> Belegzeit
    {
        get => Belegzeiten.FirstOrDefault(b => b.Wert == belege.Tage) ?? Belegzeiten[3];
        set
        {
            if (value is null || value.Wert == belege.Tage) return;
            Setzen(() => belege.Tage = value.Wert);
            _ = belege.Pflegen(gleich: true);
        }
    }

    public bool UpdatesAutomatisch
    {
        get => updates.Automatisch;
        set { if (value != updates.Automatisch) Setzen(() => updates.Automatisch = value); }
    }

    [RelayCommand] private Task UpdatesSuchen() => Ausfuehren(async () => { await updates.Suchen(); });

    [RelayCommand] private Task UpdateInstallieren() => Ausfuehren(updates.Installieren);

    public Abgleichsteuerung Abgleich => abgleich;
    public string Wege => $"Deine Buchhaltung auf mehreren Geräten: über {string.Concat(cloudkonten.Where(k => k.Verfuegbar).Select(k => k.Name + ", "))}oder über einen Ordner. Übertragen werden nur verschlüsselte Dateien.";

    public bool Biometrie => tresor.Aktueller is { } t && geraet.HatSchluessel(t.Id);

    public override async void Laden()
    {
        if (tresor.Aktueller is not { } aktueller) return;
        Tresorname = aktueller.Name;
        // Synchronisiert wird auch von selbst, während die Seite offen ist.
        abgleich.PropertyChanged -= SynchronisierungGeaendert;
        abgleich.PropertyChanged += SynchronisierungGeaendert;
        SpeicherortZeigen();
        _ = belege.Zaehlen();
        Sicherungen = [.. tresor.Sicherungen().Select(s => new Sicherungszeile(s.Datei, s.Zeit.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture), Anlasstext(s.Anlass), $"{Math.Max(1, s.Groesse / 1024):N0} KB"))];
        Module = [.. module.Alle.Select(m => new Modulschalter(m, module))];
        OnPropertyChanged(nameof(Biometrie));
        // Kein Ausfuehren: Eine Störung hier darf weder die Seite sperren noch die App beenden.
        try { BiometrieHinweis = await geraet.BiometrieHindernis(); }
        catch (Exception e)
        {
            Fehlerprotokoll.Fehler("Biometrie", e);
            BiometrieHinweis = "Biometrie ist gerade nicht verfügbar.";
        }
        BiometrieMoeglich = BiometrieHinweis is null;
    }

    private void SynchronisierungGeaendert(object? s, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(abgleich.Status)) SpeicherortZeigen();
    }

    private void SpeicherortZeigen()
    {
        if (tresor.Aktueller is not { } aktueller) return;
        (HatSpeicherort, Cloud) = (aktueller.HatSpeicherort, cloudkonten.FirstOrDefault(k => k.Schluessel == aktueller.Cloud));
        VerbundenMit = "Verbunden mit " + (Cloud?.Name ?? "einem Ordner");
        BrauchtAnmeldung = Cloud is { } cloud && (cloud.AnmeldungAbgelaufen || !cloud.Angemeldet);
        LetzterAbgleich = aktueller.LetzterAbgleich is { } z ? $"Zuletzt synchronisiert am {z.ToLocalTime():dd.MM.yyyy} um {z.ToLocalTime():HH:mm} Uhr." : "Noch nicht synchronisiert.";
    }

    [RelayCommand] private Task Umbenennen() => Ausfuehren(() => { tresor.Umbenennen(Tresorname); Dialoge.Melden("Name gespeichert."); });

    [RelayCommand]
    private Task PasswortAendern() => Ausfuehren(async () =>
    {
        if (await Dialoge.Eingeben("Passwort ändern", "Bitte gib zuerst dein aktuelles Passwort ein.", "Weiter", passwort: true) is not { } alt) return;
        await tresor.PasswortPruefen(alt);
        if (await Dialoge.Eingeben("Neues Passwort", $"Mindestens {Passwortregel.Mindestlaenge} Zeichen.", "Weiter", passwort: true) is not { } neu) return;
        if (Passwortregel.Pruefen(neu) is { } regel) throw new FachlicherFehler(regel);
        if (await Dialoge.Eingeben("Neues Passwort wiederholen", "Zur Sicherheit noch einmal.", "Ändern", passwort: true) is not { } nochmal) return;
        if (neu != nochmal) throw new FachlicherFehler("Die beiden Passwörter sind verschieden. Das alte Passwort gilt weiter.");
        await tresor.PasswortAendern(neu);
        Dialoge.Melden("Das neue Passwort gilt ab jetzt. Auf anderen Geräten gilt es nach dem nächsten Synchronisieren.");
    });

    [RelayCommand]
    private Task WiederherstellungErneuern() => Ausfuehren(async () =>
    {
        if (await Dialoge.Eingeben("Neuer Wiederherstellungsschlüssel", "Der alte Schlüssel wird ungültig. Bitte gib dein Passwort ein.", "Neu erzeugen", passwort: true) is not { } passwort) return;
        await tresor.PasswortPruefen(passwort);
        var neu = await tresor.WiederherstellungErneuern();
        if (await Dialoge.Waehlen("Neuer Wiederherstellungsschlüssel", neu + "\n\nNotiere ihn jetzt. Er wird nicht noch einmal angezeigt.", "Notiert", "Kopieren") == 1) await fenster.Kopieren(neu);
    });

    [RelayCommand]
    private Task BiometrieUmschalten() => Ausfuehren(async () =>
    {
        var id = tresor.Aktueller!.Id;
        try
        {
            if (geraet.HatSchluessel(id)) geraet.SchluesselVergessen(id);
            else
            {
                var schluessel = tresor.DatenschluesselFuerGeraet();
                try { await geraet.SchluesselHinterlegen(id, schluessel); }
                finally { Array.Clear(schluessel); }
            }
        }
        finally { OnPropertyChanged(nameof(Biometrie)); }
    });

    [RelayCommand]
    private Task Verbinden() => Ausfuehren(async () =>
    {
        var auswahl = cloudkonten.Where(k => k.Verfuegbar).ToList();
        if (await Anmeldung.Waehlen(Dialoge, "Womit synchronisieren?", "Nimm auf allen Geräten denselben Weg. Übertragen werden nur verschlüsselte Dateien.", auswahl, "Ordner auf diesem Gerät") is not { } nr || tresor.Aktueller is not { } aktueller) return;
        if (nr == auswahl.Count)
        {
            if (await fenster.OrdnerWaehlen("Ordner zum Synchronisieren wählen") is not { } kennung) return;
            await tresor.SpeicherortSetzen(kennung);
        }
        else
        {
            var konto = auswahl[nr];
            if (!konto.Angemeldet) await Anmeldung.Zeigen(Dialoge, konto);
            string ordner;
            try { ordner = await konto.OrdnerFuer(aktueller); }
            catch (FachlicherFehler) when (konto.Angemeldet)
            {
                // Eine alte Anmeldung gilt nicht mehr.
                await Anmeldung.Zeigen(Dialoge, konto);
                ordner = await konto.OrdnerFuer(aktueller);
            }
            await tresor.SpeicherortSetzen(konto.Kennung(ordner));
        }
        // Verbunden ist schon jetzt, auch wenn das erste Synchronisieren scheitert.
        try { await abgleich.Abgleichen(vonHand: true); }
        finally { Laden(); }
    });

    /// <summary>Der Vermerk über das letzte Synchronisieren bleibt dabei erhalten.</summary>
    [RelayCommand]
    private Task NeuAnmelden() => Ausfuehren(async () =>
    {
        if (Cloud is not { } konto) return;
        await Anmeldung.Zeigen(Dialoge, konto);
        try { await abgleich.Abgleichen(vonHand: true); }
        finally { Laden(); }
    });

    [RelayCommand]
    private Task SpeicherortTrennen() => Ausfuehren(async () =>
    {
        if (!await Dialoge.Bestaetigen("Synchronisieren beenden?", "Die Daten bleiben auf diesem Gerät und am Speicherort. Sie werden nur nicht mehr synchronisiert. Belege, die nur am Speicherort liegen, lädt OwnLedger vorher auf dieses Gerät.", "Beenden")) return;
        var konto = Cloud;
        try { await Dialoge.WaehrendDessen("Synchronisieren beenden", "Fehlende Belege kommen noch auf dieses Gerät. Brichst du ab, bleibt das Synchronisieren eingerichtet.", u => tresor.SpeicherortSetzen(null, uebertragung: u)); }
        catch (BelegeFehlenException e)
        {
            if (!await Dialoge.Bestaetigen("Belege fehlen auf diesem Gerät", $"{e.Anzahl:N0} Belege liegen nur am Speicherort und lassen sich gerade nicht laden. Nach dem Beenden kannst du sie auf diesem Gerät nicht mehr öffnen.", "Trotzdem beenden")) return;
            await tresor.SpeicherortSetzen(null, ohneFehlende: true);
        }
        // Die Anmeldung gilt für alle Tresore auf dem Gerät und geht erst mit dem letzten.
        if (konto is not null && tresor.Vorhandene().All(t => t.Cloud != konto.Schluessel)) konto.Abmelden();
        await abgleich.Abgleichen(vonHand: false);
        Laden();
    });

    [RelayCommand]
    private Task Abgleichen() => Ausfuehren(async () => { await abgleich.Abgleichen(vonHand: true); Laden(); });

    [RelayCommand]
    private Task Sichern() => Ausfuehren(async () => { await tresor.Sichern("manuell"); Laden(); Dialoge.Melden("Sicherung angelegt."); });

    [RelayCommand]
    private Task Zurueckspielen(Sicherungszeile sicherung) => Ausfuehren(async () =>
    {
        if (!await Dialoge.Bestaetigen("Sicherung einspielen?", $"Alle Buchungen nach dem {sicherung.Zeit} Uhr verschwinden aus der Buchhaltung. Der jetzige Stand wird vorher gesichert.", "Einspielen")) return;
        await tresor.SicherungWiederherstellen(sicherung.Datei);
        Laden();
        Dialoge.Melden("Der Stand vom " + sicherung.Zeit + " Uhr ist wiederhergestellt.");
    });

    [RelayCommand]
    private Task Exportieren() => Ausfuehren(async () =>
    {
        var fehlend = 0;
        if (!await fenster.DateiSpeichern("Export speichern", $"OwnLedger-{DateTime.Now:yyyy-MM-dd}.olbackup", ziel =>
            Dialoge.WaehrendDessen("Export", "Alles wird verschlüsselt in eine Datei geschrieben. Fehlende Belege lädt OwnLedger dafür zuerst.", async u => fehlend = await tresor.Exportieren(ziel, u)))) return;
        if (fehlend > 0) await Dialoge.Waehlen("Export unvollständig", $"Der Export ist gespeichert, aber {fehlend:N0} Belege fehlen darin. Sie liegen weder auf diesem Gerät noch am Speicherort.", "Verstanden");
        else Dialoge.Melden("Export gespeichert. Er ist verschlüsselt und lässt sich mit deinem Passwort öffnen.");
    });

    [RelayCommand]
    private Task Vollexport() => Ausfuehren(async () =>
    {
        if (!await Dialoge.Bestaetigen("Alle Daten offen exportieren?", "Du bekommst eine ZIP-Datei mit allen Buchungen, Rechnungen, Belegen und Auswertungen, die jedes andere Programm lesen kann. Sie ist nicht verschlüsselt. Bewahre sie entsprechend auf.", "Exportieren")) return;
        if (await fenster.DateiSpeichern("Vollexport speichern", $"OwnLedger-Vollexport-{DateTime.Now:yyyy-MM-dd}.zip", ziel => Task.Run(() => vollexport.Schreiben(ziel))))
            Dialoge.Melden("Vollexport gespeichert. Er ist nicht verschlüsselt.");
    });

    [RelayCommand]
    private Task Verfahrensdokumentation() => Ausfuehren(async () =>
    {
        var inhalt = vollexport.Verfahrensdokumentation();
        if (await fenster.DateiSpeichern("Vorlage speichern", "Verfahrensdokumentation.html", async ziel => await ziel.WriteAsync(inhalt)))
            Dialoge.Melden("Vorlage gespeichert. Ergänze die Stellen in eckigen Klammern.");
    });

    [ObservableProperty] private string _protokolltext = "";

    [RelayCommand] private Task ProtokollAnzeigen() => Ausfuehren(() => Protokolltext = fehlerprotokoll.Bericht(Programmversion.Voll));

    [RelayCommand] private Task ProtokollSpeichern() => Ausfuehren(() => Protokollausgabe.Speichern(fenster, fehlerprotokoll));

    [RelayCommand]
    private Task ProtokollKopieren() => Ausfuehren(async () =>
    {
        await fenster.Kopieren(fehlerprotokoll.Bericht(Programmversion.Voll));
        Dialoge.Melden("Fehlerprotokoll kopiert.");
    });

    [RelayCommand]
    private Task ProtokollLeeren() => Ausfuehren(() =>
    {
        fehlerprotokoll.Leeren();
        Protokolltext = "";
        Dialoge.Melden("Fehlerprotokoll geleert.");
    });

    [RelayCommand]
    private Task Lizenzen() => Ausfuehren(async () =>
        await fenster.DateiSpeichern("Lizenzen speichern", "OwnLedger-Lizenzen.txt", async ziel =>
        {
            await using var text = typeof(EinstellungenSeite).Assembly.GetManifestResourceStream("Lizenzen.txt")!;
            await text.CopyToAsync(ziel);
        }));

    [RelayCommand]
    private Task Pruefen() => Ausfuehren(async () =>
    {
        var fehler = await Task.Run(() =>
        {
            var liste = datenbank.Pruefen().ToList();
            if (protokoll.ErsterFehler() is { } nr) liste.Add($"Das Änderungsprotokoll ist ab Eintrag {nr} verändert.");
            return liste;
        });
        if (fehler.Count == 0) Dialoge.Melden("Datenbank und Änderungsprotokoll sind in Ordnung.");
        else await Dialoge.Waehlen("Prüfung: Fehler gefunden", string.Join("\n", fehler.Take(10)) + "\n\nSpiele am besten eine Sicherung von vorher ein.", "Verstanden");
    });

    private void Setzen(Action aktion)
    {
        try { aktion(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Dialoge.Melden("Die Einstellung konnte nicht gespeichert werden.", fehler: true); }
        OnPropertyChanged(nameof(Design));
        OnPropertyChanged(nameof(Sperrzeit));
        OnPropertyChanged(nameof(UpdatesAutomatisch));
    }

    private static string Anlasstext(string anlass) => anlass switch
    {
        "automatisch" => "Automatisch",
        "manuell" => "Von Hand",
        "konflikt" => "Anderer Stand aus einem Konflikt",
        "vor-abgleich" => "Vor dem Synchronisieren",
        "vor-wiederherstellung" => "Vor dem Einspielen",
        "import" => "Aus einer Exportdatei",
        _ => anlass,
    };
}
