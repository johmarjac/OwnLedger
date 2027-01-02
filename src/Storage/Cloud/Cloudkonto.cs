using System.Security.Cryptography;
using System.Text;
using OwnLedger.Application;
using OwnLedger.Application.Tresor;

namespace OwnLedger.Storage.Cloud;

/// <summary>Gemeinsames aller Anbieter. Die Anmeldung liegt vom Betriebssystem geschützt auf dem Gerät.</summary>
public abstract class Cloudkonto(string schluessel, string name, IGeraet geraet, Datenordner ordner) : ICloudkonto
{
    private static readonly string[] Alle = ["onedrive", "google", "nextcloud", "s3", "sftp", "ftp"];

    private readonly string _ablage = Path.Combine(ordner.Pfad, schluessel + ".bin");

    protected IGeraet Geraet { get; } = geraet;

    public string Schluessel => schluessel;
    public string Name => name;
    public abstract string Hinweis { get; }
    public virtual IReadOnlyList<Anmeldefeld> Felder => [];
    public virtual IReadOnlyDictionary<string, string> Vorgaben => new Dictionary<string, string>();
    public virtual bool Verfuegbar => Geraet.KannAnmelden;
    public bool Angemeldet => File.Exists(_ablage);
    public bool AnmeldungAbgelaufen { get; protected set; }

    public abstract Task Anmelden(IReadOnlyDictionary<string, string>? eingaben, CancellationToken abbruch);

    public virtual void Abmelden()
    {
        AnmeldungAbgelaufen = false;
        File.Delete(_ablage);
    }

    protected void Merken(string anmeldung)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_ablage)!);
        Dateien.Ersetzen(_ablage, Geraet.Schuetzen(Encoding.UTF8.GetBytes(anmeldung)));
        AnmeldungAbgelaufen = false;
    }

    protected string Gemerkt()
    {
        if (!Angemeldet) throw Abgelaufen();
        try { return Encoding.UTF8.GetString(Geraet.Entschuetzen(File.ReadAllBytes(_ablage))); }
        catch (CryptographicException) { throw Abgelaufen(); }
    }

    protected FachlicherFehler Abgelaufen()
    {
        AnmeldungAbgelaufen = true;
        return new($"Die Anmeldung bei {name} gilt nicht mehr. Bitte melde dich in den Einstellungen neu an. Auf diesem Gerät ist alles gespeichert.");
    }

    public async Task<IReadOnlyList<string>> Ordner()
    {
        try { return [.. (await Tresorordner()).Order(StringComparer.CurrentCultureIgnoreCase)]; }
        catch (IOException e) { throw new FachlicherFehler($"{name} ist gerade nicht erreichbar. Bitte prüfe deine Internetverbindung.", e); }
    }

    protected abstract Task<IEnumerable<string>> Tresorordner();

    public async Task<string> OrdnerFuer(Tresoreintrag tresor)
    {
        // Das Kürzel findet den Ordner auch nach einem Umbenennen wieder und trennt gleichnamige Tresore.
        var kuerzel = $" ({tresor.Id.ToString("N")[..8]})";
        if ((await Ordner()).FirstOrDefault(o => o.EndsWith(kuerzel, StringComparison.Ordinal)) is { } vorhanden) return vorhanden;
        var gesaeubert = new string([.. tresor.Name.Select(z => char.IsLetterOrDigit(z) || z is ' ' or '-' or '_' ? z : ' ')]).Trim();
        return (gesaeubert.Length > 60 ? gesaeubert[..60].Trim() : gesaeubert.Length == 0 ? "Tresor" : gesaeubert) + kuerzel;
    }

    public string Kennung(string tresorordner) => schluessel + ":" + tresorordner;

    /// <summary>Kurzname des Anbieters aus einer Kennung. Null bei einem Ordner des Geräts.</summary>
    internal static string? Anbieter(string? kennung) => Alle.FirstOrDefault(a => kennung?.StartsWith(a + ":", StringComparison.Ordinal) == true);

    internal abstract ISpeicherort Ort(string tresorordner);

    /// <summary>Jeder Teil eines Pfades einzeln für Adressen maskiert.</summary>
    internal static string Maskiert(string pfad) => string.Join('/', pfad.Split('/').Select(Uri.EscapeDataString));
}

/// <summary>Öffnet den Speicherort eines Anbieters oder, bei jeder anderen Kennung, einen Ordner des Geräts.</summary>
public sealed class Speicherorte(IOrdnerAnbieter ordner, IEnumerable<Cloudkonto> konten) : ISpeicherortAnbieter
{
    public Task<ISpeicherort?> Oeffnen(string kennung) => Cloudkonto.Anbieter(kennung) is { } anbieter
        ? Task.FromResult(konten.FirstOrDefault(k => k.Schluessel == anbieter)?.Ort(kennung[(anbieter.Length + 1)..]))
        : ordner.Oeffnen(kennung);
}
