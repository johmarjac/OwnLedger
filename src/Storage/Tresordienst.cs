using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using OwnLedger.Application;
using OwnLedger.Application.Tresor;
using OwnLedger.Storage.Cloud;

namespace OwnLedger.Storage;

/// <remarks>
/// Ordner je Tresor: kopf.bin (Schlüssel), buch.db (Arbeitskopie), belege/, sicherungen/, lokal.json und belege-am-ort.txt.
/// Gearbeitet wird immer auf der Arbeitskopie. Der Speicherort bekommt nur fertige, geprüfte Dateien.
/// </remarks>
public sealed class Tresordienst(
    Datenordner datenordner,
    ISchluesselverwaltung schluesselverwaltung,
    IDatenbank datenbank,
    Belegspeicher belege,
    ISpeicherortAnbieter anbieter,
    IGeraeteEinstellungen einstellungen,
    TimeProvider uhr) : ITresordienst, IDisposable
{
    private const string Hauptdatei = "buch.dbx";
    private const string Neuanfang = "buch.neu-";
    private const string Zeitformat = "yyyyMMdd-HHmmss-fff";

    private readonly SemaphoreSlim _sperre = new(1, 1);
    private Guid? _id;
    private Datenschluessel? _schluessel;

    public event EventHandler? ZustandGeaendert;
    public event EventHandler? DatenErsetzt;

    public Tresorzustand Zustand => _schluessel is null ? Tresorzustand.Gesperrt : Tresorzustand.Offen;
    public Tresoreintrag? Aktueller => _id is { } id ? Eintrag(id) : null;

    private string Wurzel => Path.Combine(datenordner.Pfad, "tresore");
    private string Geraet => einstellungen.Lesen("geraet.name") ?? Environment.MachineName;

    // ---------------------------------------------------------------- Öffnen und Sperren

    public IReadOnlyList<Tresoreintrag> Vorhandene() =>
        Directory.Exists(Wurzel)
            ? [.. Directory.EnumerateDirectories(Wurzel).Select(p => Path.GetFileName(p)!).Where(n => Guid.TryParseExact(n, "N", out _) && File.Exists(Path.Combine(Wurzel, n, "kopf.bin")))
                .Select(n => Eintrag(Guid.ParseExact(n, "N"))).OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)]
            : [];

    public Task<string> Anlegen(string name, string passwort) => Allein(async () =>
    {
        name = NamePruefen(name);
        if (_id is not null) throw new InvalidOperationException("Es ist noch ein Tresor offen.");
        var neu = await Task.Run(() => schluesselverwaltung.Erstellen(passwort));
        var id = schluesselverwaltung.TresorId(neu.Kopf);
        Directory.CreateDirectory(Ordner(id));
        LokalSchreiben(id, new(name));
        // Der Kopf kommt zuletzt: erst damit gilt der Tresor als vorhanden.
        await Task.Run(() => Aufschliessen(id, neu.Schluessel));
        Dateien.Ersetzen(Kopfpfad(id), neu.Kopf);
        return neu.Wiederherstellungsschluessel;
    }, melden: true);

    public Task Oeffnen(Guid id, string passwort) => Oeffnen(id, k => schluesselverwaltung.OeffnenMitPasswort(k, passwort));

    public Task OeffnenMitWiederherstellung(Guid id, string wiederherstellungsschluessel) =>
        Oeffnen(id, k => schluesselverwaltung.OeffnenMitWiederherstellung(k, wiederherstellungsschluessel));

    public Task OeffnenMitDatenschluessel(Guid id, byte[] datenschluessel) => Oeffnen(id, _ => new Datenschluessel([.. datenschluessel]));

    public byte[] DatenschluesselFuerGeraet() => Offen().Schluessel.Kopie();

    public Task Sperren() => Allein(() =>
    {
        Zuschliessen();
        return Task.FromResult(0);
    }, melden: true);

    public void Umbenennen(string name)
    {
        var id = Offen().Id;
        LokalSchreiben(id, LokalLesen(id) with { Name = NamePruefen(name) });
    }

    private Task Oeffnen(Guid id, Func<byte[], Datenschluessel> entsperren) => Allein(async () =>
    {
        if (_id is not null) throw new InvalidOperationException("Es ist noch ein Tresor offen.");
        await Task.Run(() => Aufschliessen(id, entsperren(File.ReadAllBytes(Kopfpfad(id)))));
        return 0;
    }, melden: true);

    private void Aufschliessen(Guid id, Datenschluessel schluessel)
    {
        try
        {
            UnfertigesAufraeumen(id);
            datenbank.Oeffnen(Datenbankpfad(id), schluessel, Geraet);
            belege.Binden(Belegordner(id), schluessel, async () => LokalLesen(id).Speicherort is { } kennung ? await anbieter.Oeffnen(kennung) : null,
                beleg => { if (LokalLesen(id).Speicherort is { } kennung) Verzeichnis(id).Ergaenzen(kennung, beleg); });
            (_id, _schluessel) = (id, schluessel);
        }
        catch
        {
            datenbank.Schliessen();
            schluessel.Dispose();
            throw;
        }
    }

    private void Zuschliessen()
    {
        try { datenbank.Schliessen(); }
        finally
        {
            belege.Loesen();
            _schluessel?.Dispose();
            (_id, _schluessel) = (null, null);
        }
    }

    public void Dispose()
    {
        Zuschliessen();
        _sperre.Dispose();
    }

    // ---------------------------------------------------------------- Schlüssel

    public Task PasswortPruefen(string passwort)
    {
        var kopf = File.ReadAllBytes(Kopfpfad(Offen().Id));
        return Task.Run(() => schluesselverwaltung.OeffnenMitPasswort(kopf, passwort).Dispose());
    }

    public Task PasswortAendern(string neuesPasswort) => Allein(async () =>
    {
        var (id, schluessel) = Offen();
        Dateien.Ersetzen(Kopfpfad(id), await Task.Run(() => schluesselverwaltung.PasswortAendern(File.ReadAllBytes(Kopfpfad(id)), schluessel, neuesPasswort)));
        return 0;
    });

    public Task<string> WiederherstellungErneuern() => Allein(async () =>
    {
        var (id, schluessel) = Offen();
        var (kopf, neu) = await Task.Run(() => schluesselverwaltung.WiederherstellungErneuern(File.ReadAllBytes(Kopfpfad(id)), schluessel));
        Dateien.Ersetzen(Kopfpfad(id), kopf);
        return neu;
    });

    // ---------------------------------------------------------------- Abgleich

    public Task SpeicherortSetzen(string? kennung, bool ohneFehlende = false, Uebertragung? uebertragung = null) => Allein(async () =>
    {
        var id = Offen().Id;
        var lokal = LokalLesen(id);
        if (!ohneFehlende && lokal.Speicherort is { } bisher && bisher != kennung && FehlendeBelege(id) is { Count: > 0 } fehlend)
        {
            try { if (await anbieter.Oeffnen(bisher) is { } ort) await BelegeHolen(fehlend, ort, uebertragung ?? new()); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or FachlicherFehler) { Fehlerprotokoll.Fehler("Belege", e); }
            if (FehlendeBelege(id).Count is > 0 and var anzahl) throw new BelegeFehlenException(anzahl);
        }
        LokalSchreiben(id, new(lokal.Name) { Speicherort = kennung });
        return 0;
    }, uebertragung);

    public Task<Abgleich> Abgleichen(bool verschwundenenNeuAnlegen = false, Uebertragung? uebertragung = null) => Allein(async () =>
    {
        var u = uebertragung ?? new();
        var id = Offen().Id;
        var lokal = LokalLesen(id);
        if (lokal.Speicherort is null) return new Abgleich(Abgleichergebnis.KeinSpeicherort);
        if (await anbieter.Oeffnen(lokal.Speicherort) is not { } ort || !await ort.Erreichbar(u.Abbruch)) return new(Abgleichergebnis.NichtErreichbar);

        using var ablage = new Zwischenablage(Ordner(id));
        var fremdeKopien = (await ort.Groessen("", u.Abbruch)).Keys.Where(n => n.EndsWith(".dbx", StringComparison.OrdinalIgnoreCase) && n != Hauptdatei && !n.StartsWith(Neuanfang, StringComparison.Ordinal)).ToList();
        var eigene = await EigeneFassung(id, ablage);
        var geaendert = eigene.Summe != lokal.Grundlagensumme;
        var (vorne, datei) = await FremdenStandLesen(ort, ablage, bekannt: geaendert ? null : lokal.Grundlage?.Id, u);

        if (vorne is null)
        {
            if (lokal.Grundlage is not null && !verschwundenenNeuAnlegen) return new(Abgleichergebnis.Verschwunden, FremdeKopien: fremdeKopien);
            await Hochladen(id, ort, eigene, vorgaenger: null, ablage, u);
            return new(Abgleichergebnis.Hochgeladen, FremdeKopien: fremdeKopien);
        }

        if (schluesselverwaltung.TresorId(vorne.Kopf) != id)
            throw new FachlicherFehler("In diesem Ordner liegt bereits ein anderer Tresor. Bitte wähle einen eigenen Ordner je Unternehmen.");

        if (vorne.Stand.Id == lokal.Versuch && vorne.Stand.Id != lokal.Grundlage?.Id)
        {
            // Das letzte Hochladen kam an, wurde aber vor dem Vermerk unterbrochen.
            lokal = lokal with { Grundlage = vorne.Stand, Grundlagensumme = lokal.Versuchssumme };
            LokalSchreiben(id, lokal);
            geaendert = eigene.Summe != lokal.Grundlagensumme;
        }

        if (vorne.Stand.Id == lokal.Grundlage?.Id)
        {
            if (geaendert)
            {
                await Hochladen(id, ort, eigene, vorne.Stand.Id, ablage, u);
                return new(Abgleichergebnis.Hochgeladen, FremdeKopien: fremdeKopien);
            }
            await BelegeHochladen(id, ort, u);
            LokalSchreiben(id, LokalLesen(id) with { LetzterAbgleich = uhr.GetUtcNow() });
            return new(Abgleichergebnis.Aktuell, FremdeKopien: fremdeKopien);
        }

        if (geaendert || lokal.Grundlage is null)
            return new(Abgleichergebnis.Konflikt, new Stand(Guid.Empty, lokal.Grundlage?.Id, File.GetLastWriteTimeUtc(Datenbankpfad(id)), Geraet), vorne.Stand, fremdeKopien);

        await Uebernehmen(id, vorne, datei!, ablage);
        return new(Abgleichergebnis.Heruntergeladen, FremdeKopien: fremdeKopien);
    }, uebertragung);

    public Task KonfliktLoesen(Konfliktwahl wahl, Uebertragung? uebertragung = null) => Allein(async () =>
    {
        var u = uebertragung ?? new();
        var id = Offen().Id;
        var ort = await anbieter.Oeffnen(LokalLesen(id).Speicherort ?? throw new InvalidOperationException("Kein Speicherort.")) ?? throw new FachlicherFehler("Der Speicherort ist nicht erreichbar.");
        using var ablage = new Zwischenablage(Ordner(id));
        var (vorne, datei) = await FremdenStandLesen(ort, ablage, bekannt: null, u);
        if (vorne is null) throw new FachlicherFehler("Der andere Stand ist nicht mehr da. Bitte synchronisiere noch einmal.");
        if (wahl == Konfliktwahl.EigenenBehalten)
        {
            StandPruefen(vorne);
            // Der andere Stand bleibt als Sicherung erhalten, hier und am Speicherort. Seine Belege liegen schon dort.
            var name = Sicherungsname("konflikt");
            Directory.CreateDirectory(Sicherungsordner(id));
            await using (var quelle = File.OpenRead(datei!)) await Dateien.Ersetzen(Path.Combine(Sicherungsordner(id), name), quelle);
            await using (var quelle = File.OpenRead(datei!)) await ort.Schreiben("backups/" + name, quelle, u.Abbruch);
            await Hochladen(id, ort, await EigeneFassung(id, ablage), vorne.Stand.Id, ablage, u);
        }
        else
        {
            var (sicherung, _) = await SicherungSchreiben(id, "konflikt");
            await BelegeHochladen(id, ort, u);
            await using (var quelle = File.OpenRead(Path.Combine(Sicherungsordner(id), sicherung.Datei))) await ort.Schreiben("backups/" + sicherung.Datei, quelle, u.Abbruch);
            await Uebernehmen(id, vorne, datei!, ablage);
        }
        return 0;
    }, uebertragung);

    public Task<Tresoreintrag> VomSpeicherortHolen(string kennung, Uebertragung? uebertragung = null) => Allein(async () =>
    {
        var u = uebertragung ?? new();
        if (await anbieter.Oeffnen(kennung) is not { } ort || !await ort.Erreichbar(u.Abbruch)) throw new FachlicherFehler("Der Speicherort ist nicht erreichbar.");
        Directory.CreateDirectory(Wurzel);
        using var ablage = new Zwischenablage(Wurzel);
        var (vorne, datei) = await FremdenStandLesen(ort, ablage, bekannt: null, u);
        if (vorne is null) throw new FachlicherFehler("In diesem Ordner liegt kein vollständiger OwnLedger-Tresor.");
        var id = schluesselverwaltung.TresorId(vorne.Kopf);
        if (File.Exists(Kopfpfad(id))) throw new FachlicherFehler("Dieser Tresor ist schon auf dem Gerät. Öffne ihn und stelle den Speicherort in den Einstellungen ein.");
        Directory.CreateDirectory(Ordner(id));
        await Standdatei.Lesen(datei!, Datenbankpfad(id));
        Verzeichnis(id).Ersetzen(kennung, []);
        LokalSchreiben(id, new("Tresor vom " + vorne.Stand.Zeit.ToLocalTime().ToString("d", CultureInfo.GetCultureInfo("de-DE")))
        {
            Speicherort = kennung, Grundlage = vorne.Stand, Grundlagensumme = Summe(vorne.Kopf, vorne.Datenbanksumme), LetzterAbgleich = uhr.GetUtcNow(),
        });
        Dateien.Ersetzen(Kopfpfad(id), vorne.Kopf);
        return Eintrag(id);
    }, uebertragung);

    private sealed record Fassung(string Datenbank, byte[] Kopf, byte[] Datenbanksumme, string Summe);

    private async Task<Fassung> EigeneFassung(Guid id, Zwischenablage ablage)
    {
        var kopie = ablage.Neu();
        await Task.Run(() => datenbank.KopieSchreiben(kopie));
        var kopf = File.ReadAllBytes(Kopfpfad(id));
        await using var datei = File.OpenRead(kopie);
        var summe = await SHA256.HashDataAsync(datei);
        return new(kopie, kopf, summe, Summe(kopf, summe));
    }

    /// <summary>
    /// Liest den Stand am Speicherort vollständig in eine lokale Datei. Ist die Hauptdatei nach einem Abbruch
    /// unvollständig, zählt die bereits fertig hochgeladene Nebendatei.
    /// </summary>
    private static async Task<(Standdatei? Anfang, string? Datei)> FremdenStandLesen(ISpeicherort ort, Zwischenablage ablage, Guid? bekannt, Uebertragung u)
    {
        if (bekannt is not null)
        {
            // Unverändert: nicht jedes Mal alles herunterladen.
            await using var probe = await ort.Lesen(Hauptdatei, u.Abbruch);
            if (probe is not null && await Standdatei.AnfangLesen(probe) is { } anfang && anfang.Stand.Id == bekannt) return (anfang, null);
        }
        if (await Holen(Hauptdatei) is { Anfang: not null } haupt) return haupt;
        (Standdatei? Anfang, string? Datei) neuester = (null, null);
        var namen = (await ort.Groessen("", u.Abbruch)).Keys;
        foreach (var name in namen.Where(n => n.StartsWith(Neuanfang, StringComparison.Ordinal)))
            if (await Holen(name) is { Anfang: { } neu } fund && (neuester.Anfang is null || neu.Stand.Zeit > neuester.Anfang.Stand.Zeit)) neuester = fund;
        return neuester.Anfang is null && namen.Contains(Hauptdatei)
            ? throw new FachlicherFehler("Der Stand am Speicherort ist unvollständig. Möglicherweise wird er gerade noch übertragen. Es wurde nichts verändert.")
            : neuester;

        async Task<(Standdatei? Anfang, string? Datei)> Holen(string name)
        {
            await using var quelle = await ort.Lesen(name, u.Abbruch);
            if (quelle is null) return (null, null);
            var datei = ablage.Neu();
            u.Beginnen("Buchhaltung wird geladen", bytes: Lesestrom.LaengeOder0(quelle));
            await using (var ziel = File.Create(datei)) await new Zaehlstrom(quelle, u).CopyToAsync(ziel, u.Abbruch);
            return (await Standdatei.Lesen(datei), datei);
        }
    }

    private async Task Hochladen(Guid id, ISpeicherort ort, Fassung eigene, Guid? vorgaenger, Zwischenablage ablage, Uebertragung u)
    {
        await BelegeHochladen(id, ort, u, nachsehen: vorgaenger is null);
        var stand = new Stand(Guid.NewGuid(), vorgaenger, uhr.GetUtcNow(), Geraet);
        var datei = ablage.Neu();
        await Task.Run(() => Standdatei.Schreiben(datei, eigene.Kopf, stand, eigene.Datenbank, _schluessel!));
        // Jeder Stand hat einen eigenen Zwischennamen, damit sich zwei Geräte nie gegenseitig eine Datei unterschieben.
        var neudatei = $"{Neuanfang}{stand.Id:N}.dbx";
        var alterVersuch = LokalLesen(id).Versuch;
        LokalSchreiben(id, LokalLesen(id) with { Versuch = stand.Id, Versuchssumme = eigene.Summe });

        var groesse = new FileInfo(datei).Length;
        u.Beginnen("Buchhaltung wird hochgeladen", bytes: groesse);
        await using (var quelle = File.OpenRead(datei)) await ort.Schreiben(neudatei, new Zaehlstrom(quelle, u), u.Abbruch);
        u.Beginnen("Übertragung wird geprüft", bytes: groesse);
        var zurueck = ablage.Neu();
        await using (var quelle = await ort.Lesen(neudatei, u.Abbruch) ?? throw new FachlicherFehler("Der Speicherort hat die Datei nicht angenommen."))
        await using (var ziel = File.Create(zurueck))
            await new Zaehlstrom(quelle, u).CopyToAsync(ziel, u.Abbruch);
        if ((await Standdatei.Lesen(zurueck))?.Stand.Id != stand.Id) throw new FachlicherFehler("Die Datei kam am Speicherort nicht vollständig an. Der vorherige Stand ist unverändert.");

        // Kurz vor dem Ersetzen noch einmal prüfen, ob inzwischen ein anderes Gerät geschrieben hat.
        await using (var jetzt = await ort.Lesen(Hauptdatei))
            if (jetzt is not null && await Standdatei.AnfangLesen(jetzt) is { } vorne && vorne.Stand.Id != vorgaenger)
            {
                await ort.Loeschen(neudatei);
                throw new FachlicherFehler("Während des Synchronisierens hat ein anderes Gerät gespeichert. Bitte synchronisiere noch einmal.");
            }
        // Ab hier ohne Abbruch: Gleich gilt der neue Stand, und das muss auch dieses Gerät wissen.
        u.Abbruch.ThrowIfCancellationRequested();
        await ort.Umbenennen(neudatei, Hauptdatei);
        await using (var jetzt = await ort.Lesen(Hauptdatei))
            if (jetzt is null || (await Standdatei.AnfangLesen(jetzt))?.Stand.Id != stand.Id)
                throw new FachlicherFehler("Gleichzeitig hat ein anderes Gerät gespeichert. Bitte synchronisiere noch einmal.");
        if (alterVersuch is { } rest) await ort.Loeschen($"{Neuanfang}{rest:N}.dbx");
        LokalSchreiben(id, LokalLesen(id) with { Grundlage = stand, Grundlagensumme = eigene.Summe, Versuch = null, Versuchssumme = null, LetzterAbgleich = uhr.GetUtcNow() });
    }

    private async Task Uebernehmen(Guid id, Standdatei vorne, string datei, Zwischenablage ablage)
    {
        StandPruefen(vorne);
        var (_, gesichert) = await SicherungSchreiben(id, "vor-abgleich");
        await DatenbankErsetzen(id, datei, gesichert, ablage);
        Dateien.Ersetzen(Kopfpfad(id), vorne.Kopf);
        // Das Öffnen kann das Schema anheben. Verglichen wird deshalb mit dem übernommenen Stand, eine Anhebung gilt als eigene Änderung.
        LokalSchreiben(id, LokalLesen(id) with { Grundlage = vorne.Stand, Grundlagensumme = Summe(vorne.Kopf, vorne.Datenbanksumme), Versuch = null, Versuchssumme = null, LetzterAbgleich = uhr.GetUtcNow() });
        DatenErsetzt?.Invoke(this, EventArgs.Empty);
    }

    private void StandPruefen(Standdatei stand)
    {
        if (!stand.GehoertZu(_schluessel!)) throw new FachlicherFehler("Der Stand wurde verändert oder gehört zu einem anderen Tresor. Er wurde nicht übernommen.");
    }

    /// <summary>Tauscht die Arbeitskopie aus. Lässt sich die neue nicht öffnen, bleibt die alte in Betrieb.</summary>
    private async Task DatenbankErsetzen(Guid id, string standdatei, byte[] gesichert, Zwischenablage ablage)
    {
        var neu = ablage.Neu();
        if (await Standdatei.Lesen(standdatei, neu) is null) throw new FachlicherFehler("Der Stand ist beschädigt. Es wurde nichts verändert.");
        var pfad = Datenbankpfad(id);
        var alt = pfad + ".alt";
        datenbank.Schliessen();
        if (!SHA256.HashData(File.ReadAllBytes(pfad)).AsSpan().SequenceEqual(gesichert))
        {
            // Seit der Sicherung wurde etwas gebucht. Das darf nicht verloren gehen.
            datenbank.Oeffnen(pfad, _schluessel!, Geraet);
            throw new FachlicherFehler("Während des Synchronisierens wurde etwas gespeichert. Es wurde nichts ersetzt, bitte synchronisiere noch einmal.");
        }
        File.Move(pfad, alt, overwrite: true);
        File.Move(neu, pfad);
        try
        {
            datenbank.Oeffnen(pfad, _schluessel!, Geraet);
        }
        catch
        {
            datenbank.Schliessen();
            File.Move(alt, pfad, overwrite: true);
            datenbank.Oeffnen(pfad, _schluessel!, Geraet);
            throw;
        }
        File.Delete(alt);
    }

    // ---------------------------------------------------------------- Belege

    /// <param name="nachsehen">Der Merkliste nicht trauen, weil der Speicherort neu oder geleert ist.</param>
    private async Task BelegeHochladen(Guid id, ISpeicherort ort, Uebertragung u, bool nachsehen = false)
    {
        var (kennung, verzeichnis) = (LokalLesen(id).Speicherort!, Verzeichnis(id));
        var bekannt = nachsehen ? null : verzeichnis.Lesen(kennung);
        List<Guid> Offene() => [.. Dateien.Belege(Belegordner(id)).Where(b => bekannt?.Contains(b) != true)];
        var offen = Offene();
        // Bei vielen offenen ist eine Abfrage billiger, als womöglich alles noch einmal zu übertragen.
        if (bekannt is null || offen.Count > 20)
        {
            bekannt = [.. (await ort.Groessen("belege", u.Abbruch)).Keys.Select(Dateien.BelegId).OfType<Guid>()];
            verzeichnis.Ersetzen(kennung, bekannt);
            offen = Offene();
        }
        if (offen.Count == 0) return;
        u.Beginnen("Belege werden hochgeladen", offen.Count, offen.Sum(b => new FileInfo(Path.Combine(Belegordner(id), Dateien.Belegname(b))).Length));
        // Der erste allein, dabei entsteht der Ordner.
        await Uebertragen(offen[0], u.Abbruch);
        await Parallel.ForEachAsync(offen.Skip(1), new ParallelOptions { MaxDegreeOfParallelism = ort.Gleichzeitig, CancellationToken = u.Abbruch }, async (beleg, _) => await Uebertragen(beleg, u.Abbruch));

        async Task Uebertragen(Guid beleg, CancellationToken abbruch)
        {
            var name = Dateien.Belegname(beleg);
            // Erst unter anderem Namen: eine halbe Datei gilt so nie als Beleg.
            await using (var quelle = File.OpenRead(Path.Combine(Belegordner(id), name))) await ort.Schreiben("belege/" + name + ".teil", new Zaehlstrom(quelle, u), abbruch);
            await ort.Umbenennen("belege/" + name + ".teil", name);
            verzeichnis.Ergaenzen(kennung, beleg);
            u.DateiFertig();
        }
    }

    private List<Guid> FehlendeBelege(Guid id)
    {
        var da = Dateien.Belege(Belegordner(id)).ToHashSet();
        return [.. datenbank.Belege().Keys.Where(b => !da.Contains(b))];
    }

    /// <summary>Was am Speicherort fehlt oder beschädigt ist, wird übergangen.</summary>
    private async Task<int> BelegeHolen(List<Guid> fehlend, ISpeicherort ort, Uebertragung u)
    {
        var groessen = datenbank.Belege();
        u.Beginnen("Belege werden geladen", fehlend.Count, fehlend.Sum(b => groessen.GetValueOrDefault(b)));
        var geholt = 0;
        await Parallel.ForEachAsync(fehlend, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = u.Abbruch }, async (beleg, _) =>
        {
            try { if (await belege.Holen(beleg, ort, u)) Interlocked.Increment(ref geholt); }
            catch (BelegBeschaedigtException e) { Fehlerprotokoll.Fehler("Belege", e); }
            u.DateiFertig();
        });
        return geholt;
    }

    public async Task<int> BelegePflegen(int? freigebenNachTagen, bool gleich = false, Uebertragung? uebertragung = null)
    {
        var u = uebertragung ?? new();
        // Ohne die Sperre: Synchronisieren und Arbeiten gehen währenddessen weiter.
        var id = Offen().Id;
        var lokal = LokalLesen(id);
        if (lokal.Speicherort is not { } kennung || await anbieter.Oeffnen(kennung) is not { } ort) return 0;
        var geholt = freigebenNachTagen is null && FehlendeBelege(id) is { Count: > 0 } fehlend ? await BelegeHolen(fehlend, ort, u) : 0;
        if (!gleich && uhr.GetUtcNow() - lokal.BelegeVerglichen < TimeSpan.FromHours(20)) return geholt;

        var vorne = (await ort.Groessen("belege", u.Abbruch)).Where(d => Dateien.BelegId(d.Key) is not null).ToDictionary(d => Dateien.BelegId(d.Key)!.Value, d => d.Value);
        u.Abbruch.ThrowIfCancellationRequested();
        await Allein(() =>
        {
            if (_id != id || LokalLesen(id) is not { } jetzt || jetzt.Speicherort != kennung) return Task.FromResult(0);
            var grenze = freigebenNachTagen is { } tage ? uhr.GetUtcNow().UtcDateTime.AddDays(-tage) : DateTime.MinValue;
            foreach (var datei in Dateien.Belege(Belegordner(id)).Select(b => (Id: b, Datei: new FileInfo(Path.Combine(Belegordner(id), Dateien.Belegname(b))))).ToList())
            {
                if (!vorne.TryGetValue(datei.Id, out var groesse)) continue;
                // Am Speicherort unvollständig: aus der Liste nehmen, dann überträgt ihn das nächste Synchronisieren noch einmal.
                if (groesse >= 0 && groesse != datei.Datei.Length) vorne.Remove(datei.Id);
                else if (groesse >= 0 && datei.Datei.LastWriteTimeUtc < grenze) datei.Datei.Delete();
            }
            Verzeichnis(id).Ersetzen(kennung, vorne.Keys);
            LokalSchreiben(id, jetzt with { BelegeVerglichen = uhr.GetUtcNow() });
            return Task.FromResult(0);
        });
        return geholt;
    }

    public Belegbestand Belegbestand()
    {
        var da = new DirectoryInfo(Belegordner(Offen().Id)).EnumerateFiles("*.bin").ToDictionary(d => d.Name, d => d.Length);
        var alle = datenbank.Belege();
        return new(alle.Count, alle.Keys.Count(b => da.ContainsKey(Dateien.Belegname(b))), da.Values.Sum());
    }

    // ---------------------------------------------------------------- Sicherungen

    public Task<Sicherung> Sichern(string anlass) => Allein(async () =>
    {
        var id = Offen().Id;
        var (neu, _) = await SicherungSchreiben(id, anlass);
        var alle = SicherungenLesen(id);
        var behalten = Aufraeumregel.Behalten(alle, s => s.Zeit, s => s.Anlass == "konflikt", uhr.GetUtcNow());
        foreach (var s in alle.Where(s => !behalten.Contains(s))) File.Delete(Path.Combine(Sicherungsordner(id), s.Datei));
        return neu;
    });

    public IReadOnlyList<Sicherung> Sicherungen() => SicherungenLesen(Offen().Id);

    public Task SicherungWiederherstellen(string datei) => Allein(async () =>
    {
        var (id, schluessel) = Offen();
        if (SicherungenLesen(id).All(s => s.Datei != datei)) throw new FachlicherFehler("Diese Sicherung gibt es nicht mehr.");
        var pfad = Path.Combine(Sicherungsordner(id), datei);
        if (await Standdatei.Lesen(pfad) is not { } stand || !stand.GehoertZu(schluessel)) throw new FachlicherFehler("Die Sicherung ist beschädigt. Es wurde nichts verändert.");
        using var ablage = new Zwischenablage(Ordner(id));
        var (_, gesichert) = await SicherungSchreiben(id, "vor-wiederherstellung");
        // Das aktuelle Passwort bleibt gültig, der Kopf der Sicherung wird nicht übernommen.
        await DatenbankErsetzen(id, pfad, gesichert, ablage);
        DatenErsetzt?.Invoke(this, EventArgs.Empty);
        return 0;
    });

    private async Task<(Sicherung Sicherung, byte[] Datenbanksumme)> SicherungSchreiben(Guid id, string anlass)
    {
        using var ablage = new Zwischenablage(Ordner(id));
        Directory.CreateDirectory(Sicherungsordner(id));
        var eigene = await EigeneFassung(id, ablage);
        var datei = ablage.Neu();
        var stand = new Stand(Guid.NewGuid(), LokalLesen(id).Grundlage?.Id, uhr.GetUtcNow(), Geraet);
        await Task.Run(() => Standdatei.Schreiben(datei, eigene.Kopf, stand, eigene.Datenbank, _schluessel!));
        var name = Sicherungsname(anlass);
        File.Move(datei, Path.Combine(Sicherungsordner(id), name));
        return (SicherungLesen(Path.Combine(Sicherungsordner(id), name))!, eigene.Datenbanksumme);
    }

    private string Sicherungsname(string anlass) => $"{uhr.GetUtcNow().UtcDateTime.ToString(Zeitformat, CultureInfo.InvariantCulture)}-{anlass}.dbx";

    private List<Sicherung> SicherungenLesen(Guid id) =>
        Directory.Exists(Sicherungsordner(id))
            ? [.. Directory.EnumerateFiles(Sicherungsordner(id), "*.dbx").Select(SicherungLesen).OfType<Sicherung>().OrderByDescending(s => s.Zeit)]
            : [];

    private static Sicherung? SicherungLesen(string pfad)
    {
        var name = Path.GetFileNameWithoutExtension(pfad);
        return name.Length > Zeitformat.Length + 1 && DateTimeOffset.TryParseExact(name[..Zeitformat.Length], Zeitformat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var zeit)
            ? new(Path.GetFileName(pfad), zeit, name[(Zeitformat.Length + 1)..], new FileInfo(pfad).Length)
            : null;
    }

    // ---------------------------------------------------------------- Export und Import

    public Task<int> Exportieren(Stream ziel, Uebertragung? uebertragung = null) => Allein(async () =>
    {
        var (id, schluessel) = Offen();
        if (LokalLesen(id).Speicherort is { } kennung && FehlendeBelege(id) is { Count: > 0 } fehlend && await anbieter.Oeffnen(kennung) is { } ort)
        {
            try
            {
                if (!await ort.Erreichbar(uebertragung?.Abbruch ?? default)) throw new BelegeFehlenException(fehlend.Count);
                await BelegeHolen(fehlend, ort, uebertragung ?? new());
            }
            catch (IOException) { throw new BelegeFehlenException(FehlendeBelege(id).Count); }
        }
        using var ablage = new Zwischenablage(Ordner(id));
        var eigene = await EigeneFassung(id, ablage);
        var datei = ablage.Neu();
        await Task.Run(() => Standdatei.Schreiben(datei, eigene.Kopf, new(Guid.NewGuid(), LokalLesen(id).Grundlage?.Id, uhr.GetUtcNow(), Geraet), eigene.Datenbank, schluessel));
        // Erst lokal fertigstellen: Ziele auf Android erlauben kein Springen in der Datei.
        var paket = ablage.Neu();
        await using (var zip = await ZipFile.OpenAsync(paket, ZipArchiveMode.Create))
        {
            await zip.CreateEntryFromFileAsync(datei, Hauptdatei, CompressionLevel.NoCompression);
            foreach (var beleg in Dateien.Belege(Belegordner(id)).Select(Dateien.Belegname))
                await zip.CreateEntryFromFileAsync(Path.Combine(Belegordner(id), beleg), "belege/" + beleg, CompressionLevel.NoCompression);
        }
        await using var fertig = File.OpenRead(paket);
        await fertig.CopyToAsync(ziel);
        await ziel.FlushAsync();
        return FehlendeBelege(id).Count;
    }, uebertragung);

    public Task<Tresoreintrag> Importieren(Stream quelle) => Allein(async () =>
    {
        Directory.CreateDirectory(Wurzel);
        using var ablage = new Zwischenablage(Wurzel);
        var paket = ablage.Neu();
        await using (var ziel = File.Create(paket)) await quelle.CopyToAsync(ziel);
        try
        {
            await using var zip = await ZipFile.OpenReadAsync(paket);
            var haupt = zip.GetEntry(Hauptdatei) ?? throw new InvalidDataException();
            var datei = ablage.Neu();
            await haupt.ExtractToFileAsync(datei);
            if (await Standdatei.Lesen(datei) is not { } stand) throw new InvalidDataException();
            var id = schluesselverwaltung.TresorId(stand.Kopf);
            var vorhanden = File.Exists(Kopfpfad(id));
            Directory.CreateDirectory(Belegordner(id));
            foreach (var eintrag in zip.Entries)
                if (eintrag.FullName.StartsWith("belege/", StringComparison.Ordinal) && Dateien.BelegId(eintrag.Name) is { } beleg && !File.Exists(Path.Combine(Belegordner(id), Dateien.Belegname(beleg))))
                {
                    await using var inhalt = await eintrag.OpenAsync();
                    await Dateien.Ersetzen(Path.Combine(Belegordner(id), Dateien.Belegname(beleg)), inhalt);
                }
            if (vorhanden)
            {
                // Nichts überschreiben: Der eingelesene Stand steht danach unter den Sicherungen bereit.
                Directory.CreateDirectory(Sicherungsordner(id));
                File.Move(datei, Path.Combine(Sicherungsordner(id), Sicherungsname("import")));
                return Eintrag(id);
            }
            await Standdatei.Lesen(datei, Datenbankpfad(id));
            LokalSchreiben(id, new("Tresor vom " + stand.Stand.Zeit.ToLocalTime().ToString("d", CultureInfo.GetCultureInfo("de-DE"))));
            Dateien.Ersetzen(Kopfpfad(id), stand.Kopf);
            return Eintrag(id);
        }
        catch (InvalidDataException e)
        {
            throw new FachlicherFehler("Die Datei ist kein vollständiger OwnLedger-Export.", e);
        }
    });

    public Task VomGeraetEntfernen(Guid id) => Allein(() =>
    {
        if (_id == id) throw new InvalidOperationException("Der Tresor ist noch offen.");
        // Zuerst der Kopf, damit ein Abbruch keinen halben Tresor in der Liste hinterlässt.
        File.Delete(Kopfpfad(id));
        Directory.Delete(Ordner(id), recursive: true);
        return Task.FromResult(0);
    });

    // ---------------------------------------------------------------- Hilfen

    private async Task<T> Allein<T>(Func<Task<T>> arbeit, Uebertragung? uebertragung = null, bool melden = false)
    {
        T ergebnis;
        await _sperre.WaitAsync(uebertragung?.Abbruch ?? default);
        try { ergebnis = await arbeit(); }
        catch (IOException e) when (e.HResult is unchecked((int)0x80070070) or unchecked((int)0x80070027) or 28)
        {
            throw new FachlicherFehler("Der Speicherplatz reicht nicht aus. Es wurde nichts überschrieben.", e);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Fehlerprotokoll.Fehler("Tresor", e);
            throw new FachlicherFehler("Der Zugriff auf eine Datei ist fehlgeschlagen: " + e.Message, e);
        }
        finally { _sperre.Release(); }
        if (melden) ZustandGeaendert?.Invoke(this, EventArgs.Empty);
        return ergebnis;
    }

    private void UnfertigesAufraeumen(Guid id)
    {
        // Rest eines unterbrochenen Austauschs: Fehlt die Arbeitskopie, gilt die alte. Sonst ist die neue bereits vollständig.
        var alt = Datenbankpfad(id) + ".alt";
        if (File.Exists(alt))
        {
            if (File.Exists(Datenbankpfad(id))) File.Delete(alt);
            else File.Move(alt, Datenbankpfad(id));
        }
        foreach (var rest in Directory.GetFiles(Ordner(id), "tmp-*")) File.Delete(rest);
    }

    private static string NamePruefen(string name) =>
        name.Trim() is { Length: > 0 and <= 100 } gekuerzt ? gekuerzt : throw new FachlicherFehler("Bitte gib einen Namen mit höchstens 100 Zeichen ein.");

    private static string Summe(byte[] kopf, byte[] datenbanksumme) => Convert.ToHexString(SHA256.HashData([.. kopf, .. datenbanksumme]));

    private (Guid Id, Datenschluessel Schluessel) Offen() =>
        _id is { } id && _schluessel is { } schluessel ? (id, schluessel) : throw new InvalidOperationException("Der Tresor ist gesperrt.");

    private Tresoreintrag Eintrag(Guid id)
    {
        var lokal = LokalLesen(id);
        return new(id, lokal.Name, lokal.Speicherort is not null, lokal.LetzterAbgleich, Cloudkonto.Anbieter(lokal.Speicherort));
    }

    private Lokalstand LokalLesen(Guid id)
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllBytes(Path.Combine(Ordner(id), "lokal.json")), StandJson.Default.Lokalstand) ?? new("Tresor");
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            // Ohne Vermerk behandelt der Abgleich beide Seiten als verschieden und fragt nach. Es geht nichts verloren.
            return new("Tresor");
        }
    }

    private void LokalSchreiben(Guid id, Lokalstand lokal) => Dateien.Ersetzen(Path.Combine(Ordner(id), "lokal.json"), JsonSerializer.SerializeToUtf8Bytes(lokal, StandJson.Default.Lokalstand));

    private string Ordner(Guid id) => Path.Combine(Wurzel, id.ToString("N"));
    private string Kopfpfad(Guid id) => Path.Combine(Ordner(id), "kopf.bin");
    private string Datenbankpfad(Guid id) => Path.Combine(Ordner(id), "buch.db");
    private string Belegordner(Guid id) => Path.Combine(Ordner(id), "belege");
    private Belegverzeichnis Verzeichnis(Guid id) => new(Path.Combine(Ordner(id), "belege-am-ort.txt"));
    private string Sicherungsordner(Guid id) => Path.Combine(Ordner(id), "sicherungen");

    /// <summary>Verschlüsselte Zwischendateien, die am Ende verschwinden.</summary>
    private sealed class Zwischenablage(string ordner) : IDisposable
    {
        private readonly List<string> _dateien = [];

        public string Neu()
        {
            var pfad = Path.Combine(ordner, "tmp-" + Guid.NewGuid().ToString("N"));
            _dateien.Add(pfad);
            return pfad;
        }

        public void Dispose()
        {
            foreach (var datei in _dateien) File.Delete(datei);
        }
    }
}
