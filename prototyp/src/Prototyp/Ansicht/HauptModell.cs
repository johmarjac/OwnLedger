using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Security.Cryptography;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Prototyp.Dienste;

namespace Prototyp.Ansicht;

public sealed record Ergebnis(string Pruefung, bool Ok, string Detail)
{
    public string Zeichen => Ok ? "OK" : "FEHLER";
}

public sealed partial class HauptModell(IGeraet geraet) : ObservableObject
{
    private const int Zeilen = 5000;
    private readonly string _pfad = Path.Combine(geraet.Datenordner, "prototyp.dbx");
    private byte[]? _schluessel;
    private List<Buchung> _alle = [];

    public ObservableCollection<Ergebnis> Ergebnisse { get; } = [];
    public string[] Kategorien => Datenbank.Kategorien;
    public string GeraeteName => geraet.Name;
    public bool HatKamera => geraet.HatKamera;

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SpeichernCommand), nameof(BiometrieEinrichtenCommand))] private bool _offen;
    [ObservableProperty] private string _passwort = "";
    [ObservableProperty] private IReadOnlyList<Buchung> _buchungen = [];
    [ObservableProperty] private string _suche = "";
    [ObservableProperty] private string _anzahl = "Noch keine Daten. Zuerst unter „Tresor“ anlegen.";
    [ObservableProperty] private DateTime? _datum = DateTime.Today;
    [ObservableProperty] private string _betrag = "";
    [ObservableProperty] private string _beschreibung = "";
    [ObservableProperty] private string _kategorie = Datenbank.Kategorien[0];
    [ObservableProperty] private string _notizen = "";
    [ObservableProperty] private string _meldung = "";
    [ObservableProperty] private Bitmap? _foto;

    public static readonly string[] AlleDesigns = ["Wie im System", "Hell", "Dunkel"];
    public string[] Designs => AlleDesigns;
    private string DesignPfad => Path.Combine(geraet.Datenordner, "design.txt");
    private string? _design;

    /// <summary>Gewähltes Design, bleibt über Neustarts erhalten.</summary>
    public string Design
    {
        get => _design ??= File.Exists(DesignPfad) && Designs.Contains(File.ReadAllText(DesignPfad)) ? File.ReadAllText(DesignPfad) : Designs[0];
        set
        {
            if (value is null || !SetProperty(ref _design, value)) return;
            DesignAnwenden();
            try { File.WriteAllText(DesignPfad, value); }
            catch (IOException e) { Meldung = "Design konnte nicht gespeichert werden: " + e.Message; }
        }
    }

    public void DesignAnwenden() => Avalonia.Application.Current!.RequestedThemeVariant = Design switch
    {
        "Hell" => Avalonia.Styling.ThemeVariant.Light,
        "Dunkel" => Avalonia.Styling.ThemeVariant.Dark,
        _ => Avalonia.Styling.ThemeVariant.Default,
    };

    partial void OnSucheChanged(string value) => Filtern();

    private void Filtern()
    {
        Buchungen = Suche.Length == 0 ? _alle
            : _alle.Where(b => b.Beschreibung.Contains(Suche, StringComparison.CurrentCultureIgnoreCase)
                            || b.Kategorie.Contains(Suche, StringComparison.CurrentCultureIgnoreCase)
                            || b.Betrag.Contains(Suche)).ToList();
        Anzahl = $"{Buchungen.Count:N0} von {_alle.Count:N0} Buchungen";
    }

    /// <summary>Führt eine Prüfung aus und hält Ergebnis und Dauer fest.</summary>
    public async Task<bool> PruefenAsync(string name, Func<Task<string>> pruefung)
    {
        var uhr = Stopwatch.StartNew();
        try
        {
            var detail = await pruefung();
            Ergebnisse.Add(new(name, true, $"{detail} ({uhr.ElapsedMilliseconds} ms)"));
            return true;
        }
        catch (OperationCanceledException) { Ergebnisse.Add(new(name, false, "abgebrochen")); }
        catch (Exception e)
        {
            Ergebnisse.Add(new(name, false, $"{e.GetType().Name}: {e.Message}"));
            Meldung = $"{name}: {e.Message}";
        }
        return false;
    }

    private Task<bool> ImHintergrund(string name, Func<string> pruefung) => PruefenAsync(name, () => Task.Run(pruefung));

    [RelayCommand]
    private async Task TresorAnlegen()
    {
        if (Passwort.Length == 0) { Meldung = "Bitte ein Testpasswort eingeben."; return; }
        Meldung = "";
        Sperren();
        var salt = RandomNumberGenerator.GetBytes(16);
        var passwort = Passwort;
        byte[] schluessel = [];
        if (!await ImHintergrund("Schlüsselableitung (Argon2id, 64 MB)", () => { schluessel = Krypto.Ableiten(passwort, salt); return "abgeleitet"; })) return;
        var db = new Datenbank(_pfad, schluessel);
        if (!await ImHintergrund("Datenbank schreiben", () =>
            {
                File.Delete(_pfad);
                File.WriteAllBytes(_pfad + ".salt", salt);
                db.TestdatenAnlegen(Zeilen);
                return $"{Zeilen} Buchungen";
            })) return;
        await ImHintergrund("Falscher Schlüssel", () => Pruefungen.FalscherSchluessel(_pfad));
        await ImHintergrund("Verschlüsselung", () => Pruefungen.KeinKlartext(_pfad));
        await LadenAsync(schluessel);
    }

    [RelayCommand]
    private async Task TresorOeffnen()
    {
        Meldung = "";
        if (!File.Exists(_pfad)) { Meldung = "Es gibt noch keinen Tresor."; return; }
        var passwort = Passwort;
        byte[] schluessel = [];
        if (await ImHintergrund("Schlüsselableitung (Argon2id, 64 MB)", () => { schluessel = Krypto.Ableiten(passwort, File.ReadAllBytes(_pfad + ".salt")); return "abgeleitet"; }))
            await LadenAsync(schluessel);
    }

    private async Task LadenAsync(byte[] schluessel)
    {
        var liste = new List<Buchung>();
        if (!await ImHintergrund("Datenbank lesen", () => { liste = new Datenbank(_pfad, schluessel).Alle(); return $"{liste.Count} Buchungen"; }))
        {
            Meldung = "Öffnen fehlgeschlagen. Passwort prüfen.";
            return;
        }
        (_schluessel, _alle, Offen, Passwort) = (schluessel, liste, true, "");
        Filtern();
        Meldung = "Tresor ist offen.";
    }

    [RelayCommand]
    private void Sperren()
    {
        if (_schluessel is not null) CryptographicOperations.ZeroMemory(_schluessel);
        (_schluessel, _alle, Offen) = (null, [], false);
        Foto = null;
        Filtern();
        Meldung = "Tresor ist gesperrt.";
    }

    [RelayCommand(CanExecute = nameof(Offen))]
    private async Task Speichern()
    {
        if (Datum is not { } datum) { Meldung = "Bitte ein Datum wählen."; return; }
        if (!Geld.Lesen(Betrag, out var cent)) { Meldung = "Betrag nicht lesbar. Beispiel: 1.234,56"; return; }
        if (Beschreibung.Trim().Length == 0) { Meldung = "Bitte eine Beschreibung eingeben."; return; }
        var neu = new Buchung(0, DateOnly.FromDateTime(datum), Beschreibung.Trim(), Kategorie, cent);
        var schluessel = _schluessel!;
        if (!await ImHintergrund("Formular speichern", () => { new Datenbank(_pfad, schluessel).Einfuegen([neu]); return Geld.Text(cent); })) { Meldung = "Speichern fehlgeschlagen, siehe Protokoll."; return; }
        await LadenAsync(schluessel);
        (Betrag, Beschreibung, Notizen) = ("", "", "");
        Meldung = $"Gespeichert: {neu.Beschreibung}, {neu.Betrag}";
    }

    [RelayCommand]
    private async Task FotoAufnehmen()
    {
        await PruefenAsync("Kamera", async () =>
        {
            var bytes = await geraet.FotoAufnehmenAsync() ?? throw new OperationCanceledException();
            return await BelegPruefenAsync(bytes);
        });
    }

    /// <summary>Verschlüsselt den Beleg, liest ihn zurück, vergleicht bitgenau und zeigt ihn an.</summary>
    public async Task<string> BelegPruefenAsync(byte[] original)
    {
        var schluessel = RandomNumberGenerator.GetBytes(32);
        var pfad = Path.Combine(geraet.Datenordner, "beleg-test.bin");
        var (bild, text) = await Task.Run(() =>
        {
            try
            {
                File.WriteAllBytes(pfad, Krypto.Verschluesseln(original, schluessel));
                var zurueck = Krypto.Entschluesseln(File.ReadAllBytes(pfad), schluessel);
                if (!zurueck.AsSpan().SequenceEqual(original)) throw new IOException("Beleg kam verändert zurück.");
                using var strom = new MemoryStream(zurueck);
                using var voll = new Bitmap(strom);
                strom.Position = 0;
                return (Bitmap.DecodeToWidth(strom, 800), $"{voll.PixelSize.Width} x {voll.PixelSize.Height} Pixel, {original.Length / 1024} KB, bitgenau zurückgelesen");
            }
            finally { File.Delete(pfad); }
        });
        Foto = bild;
        return text;
    }

    [RelayCommand(CanExecute = nameof(Offen))]
    private Task BiometrieEinrichten() => PruefenAsync("Biometrie einrichten", async () =>
    {
        if (await geraet.BiometrieHindernisAsync() is { } grund) throw new NotSupportedException(grund);
        await geraet.SchluesselHinterlegenAsync(_schluessel!.ToArray());
        return "Schlüssel hinterlegt";
    });

    [RelayCommand]
    private async Task BiometrieOeffnen()
    {
        byte[] schluessel = [];
        if (await PruefenAsync("Biometrisch entsperren", async () => { schluessel = await geraet.SchluesselEntsperrenAsync(); return "Schlüssel freigegeben"; }))
            await LadenAsync(schluessel);
    }

    public Task OrdnerPruefenAsync(IStorageFolder ordner, string name) => PruefenAsync(name, async () => $"{ordner.Name}: {await Pruefungen.OrdnerAsync(ordner)}");

    public string LesezeichenPfad => Path.Combine(geraet.Datenordner, "ordner.txt");

    public string Bericht() => $"Prototyp-Protokoll, {geraet.Name}, {DateTime.Now:dd.MM.yyyy HH:mm}\n"
        + string.Join('\n', Ergebnisse.Select(e => $"[{e.Zeichen}] {e.Pruefung}: {e.Detail}"));
}
