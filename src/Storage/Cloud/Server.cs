using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using OwnLedger.Application;
using OwnLedger.Application.Tresor;

namespace OwnLedger.Storage.Cloud;

/// <summary>Eine angemeldete Verbindung zu einem Dateiserver. Sie macht immer nur eines zur Zeit.</summary>
internal interface IServerzugang : IDisposable
{
    /// <summary>Scheitert, wenn die Verbindung während einer Pause verloren ging.</summary>
    Task Wachhalten(CancellationToken abbruch);
    /// <summary>Leer, wenn der Ordner fehlt.</summary>
    Task<List<(string Name, bool IstOrdner, long Groesse)>> Kinder(string pfad, CancellationToken abbruch);
    Task<(Stream Inhalt, long? Laenge)?> Lesen(string pfad, CancellationToken abbruch);
    /// <returns>Falsch, wenn der Ordner fehlt.</returns>
    Task<bool> Schreiben(string pfad, Stream inhalt, CancellationToken abbruch);
    Task Umbenennen(string pfad, string ziel);
    Task Loeschen(string pfad);
    Task OrdnerAnlegen(string pfad);
}

/// <param name="Fingerabdruck">Vom Benutzer bestätigter Schlüssel des Servers. Leer, wenn ihn eine Zertifizierungsstelle beglaubigt.</param>
internal sealed record Serverdaten(string Server, int Port, string Benutzer, string Passwort, string Ordner, string Fingerabdruck, string Zusatz);

/// <summary>Gemeinsames von SFTP und FTP: Anmeldedaten und ein Vorrat offener Verbindungen.</summary>
public abstract class Serverkonto(string schluessel, string name, int standardport, IGeraet geraet, Datenordner ordner, TimeProvider uhr) : Cloudkonto(schluessel, name, geraet, ordner), IDisposable
{
    private static readonly TimeSpan Ungeprueft = TimeSpan.FromSeconds(20);
    private readonly ConcurrentBag<(IServerzugang Zugang, DateTimeOffset Zuletzt)> _frei = [];

    internal abstract Task<IServerzugang> Verbinden(Serverdaten daten, CancellationToken abbruch);

    /// <summary>Was zusätzlich gespeichert wird, bei SFTP der private Schlüssel.</summary>
    private protected abstract string Zusatz(IReadOnlyDictionary<string, string> eingaben);

    public override IReadOnlyDictionary<string, string> Vorgaben => Angemeldet && Anmeldung() is var d
        ? new Dictionary<string, string> { ["server"] = d.Server, ["port"] = d.Port.ToString(CultureInfo.InvariantCulture), ["benutzer"] = d.Benutzer, ["ordner"] = d.Ordner }
        : new Dictionary<string, string> { ["port"] = standardport.ToString(CultureInfo.InvariantCulture), ["ordner"] = "OwnLedger" };

    private Serverdaten Anmeldung() => Gemerkt().Split('\n').Select(t => Encoding.UTF8.GetString(Convert.FromBase64String(t))).ToArray() is [var server, var port, var benutzer, var passwort, var ziel, var finger, var zusatz]
        ? new(server, int.Parse(port, CultureInfo.InvariantCulture), benutzer, passwort, ziel, finger, zusatz) : throw Abgelaufen();

    public override async Task Anmelden(IReadOnlyDictionary<string, string>? eingaben, CancellationToken abbruch)
    {
        eingaben ??= new Dictionary<string, string>();
        string Wert(string feld) => eingaben.GetValueOrDefault(feld)?.Trim() ?? "";
        var server = Wert("server");
        if (server.Contains('/') || server.Contains(' ') || server.Length == 0) throw new FachlicherFehler("Bitte gib nur den Namen des Servers ein, zum Beispiel files.example.de.");
        if (!int.TryParse(Wert("port"), CultureInfo.InvariantCulture, out var port) || port is < 1 or > 65535) throw new FachlicherFehler("Der Port ist eine Zahl bis 65535.");
        var ziel = Wert("ordner").TrimEnd('/');
        if (ziel.Length == 0 || ziel.Split('/').Contains("..")) throw new FachlicherFehler("Bitte gib einen Ordner an, den nur OwnLedger benutzt.");
        var daten = new Serverdaten(server, port, Wert("benutzer"), eingaben.GetValueOrDefault("passwort") ?? "", ziel, Wert(ServerUnbekanntException.Feld), Zusatz(eingaben));
        try
        {
            using var zugang = await Task.Run(() => Verbinden(daten, abbruch), abbruch);
            await zugang.OrdnerAnlegen(ziel);
            await zugang.Kinder(ziel, abbruch);
        }
        catch (ServerdatenFalschException) { throw new FachlicherFehler("Der Server nimmt den Benutzernamen, das Passwort oder den Schlüssel nicht an."); }
        catch (Exception e) when (e is not (FachlicherFehler or OperationCanceledException))
        {
            Fehlerprotokoll.Fehler(Name, e);
            throw new FachlicherFehler("Die Verbindung zum Server ist gescheitert. Bitte prüfe Adresse, Port, Ordner und deine Internetverbindung.", e);
        }
        VerbindungenTrennen();
        Merken(string.Join('\n', new[] { daten.Server, daten.Port.ToString(CultureInfo.InvariantCulture), daten.Benutzer, daten.Passwort, daten.Ordner, daten.Fingerabdruck, daten.Zusatz }.Select(t => Convert.ToBase64String(Encoding.UTF8.GetBytes(t)))));
    }

    public override void Abmelden()
    {
        VerbindungenTrennen();
        base.Abmelden();
    }

    /// <summary>Der Server weist sich anders aus als beim Anmelden.</summary>
    private protected FachlicherFehler AndererServer()
    {
        AnmeldungAbgelaufen = true;
        return new($"Der Server weist sich mit einem anderen Schlüssel aus als bei der Anmeldung. Vielleicht wurde er neu eingerichtet, vielleicht gibt sich jemand für ihn aus. Es wurde nichts übertragen. Ist die Änderung bekannt, melde dich in den Einstellungen neu an.");
    }

    internal string Basis => Anmeldung().Ordner;

    /// <summary>Arbeitet im Hintergrund mit einer freien Verbindung. Nach einer Störung wird sie nicht wieder benutzt.</summary>
    internal Task<T> Mit<T>(Func<IServerzugang, Task<T>> arbeit, CancellationToken abbruch = default, bool behalten = false) => Task.Run(async () =>
    {
        IServerzugang? zugang = null;
        try
        {
            zugang = await Nehmen(abbruch);
            var ergebnis = await arbeit(zugang);
            if (!behalten || ergebnis is null) Zurueck(zugang);
            return ergebnis;
        }
        catch (Exception e)
        {
            zugang?.Dispose();
            if (e is ServerdatenFalschException) throw Abgelaufen();
            if (e is FachlicherFehler or OperationCanceledException or IOException) throw;
            abbruch.ThrowIfCancellationRequested();
            Fehlerprotokoll.Fehler(Name, e);
            throw new IOException("Der Server meldet einen Fehler: " + e.Message, e);
        }
    }, abbruch);

    private async Task<IServerzugang> Nehmen(CancellationToken abbruch)
    {
        while (_frei.TryTake(out var frei))
        {
            if (uhr.GetUtcNow() - frei.Zuletzt < Ungeprueft) return frei.Zugang;
            try
            {
                await frei.Zugang.Wachhalten(abbruch);
                return frei.Zugang;
            }
            catch (Exception) when (!abbruch.IsCancellationRequested) { frei.Zugang.Dispose(); }
        }
        return await Verbinden(Anmeldung(), abbruch);
    }

    internal void Zurueck(IServerzugang zugang) => _frei.Add((zugang, uhr.GetUtcNow()));

    private void VerbindungenTrennen()
    {
        while (_frei.TryTake(out var frei)) _ = Task.Run(frei.Zugang.Dispose);
    }

    protected override Task<IEnumerable<string>> Tresorordner() => Mit(async z => (await z.Kinder(Basis, default)).Where(k => k.IstOrdner).Select(k => k.Name));

    internal override ISpeicherort Ort(string tresorordner) => new Serverordner(this, tresorordner);

    public void Dispose()
    {
        while (_frei.TryTake(out var frei)) frei.Zugang.Dispose();
        GC.SuppressFinalize(this);
    }
}

internal sealed class ServerdatenFalschException(Exception innen) : Exception(innen.Message, innen);

internal sealed class Serverordner(Serverkonto konto, string ordner) : ISpeicherort
{
    public string Name => konto.Name + ", " + ordner;
    /// <summary>Jede Übertragung braucht eine eigene Verbindung, und viele Server erlauben nur wenige.</summary>
    public int Gleichzeitig => 2;

    public async Task<bool> Erreichbar(CancellationToken abbruch = default)
    {
        try { return await konto.Mit(async z => { await z.Wachhalten(abbruch); return true; }, abbruch); }
        catch (IOException) { return false; }
    }

    public async Task<IReadOnlyDictionary<string, long>> Groessen(string unterordner, CancellationToken abbruch = default) =>
        (await konto.Mit(z => z.Kinder(Pfad(unterordner), abbruch), abbruch)).Where(k => !k.IstOrdner).ToDictionary(k => k.Name, k => k.Groesse);

    public Task<Stream?> Lesen(string pfad, CancellationToken abbruch = default) => konto.Mit<Stream?>(async z =>
    {
        if (await z.Lesen(Pfad(pfad), abbruch) is not var (inhalt, laenge)) return null;
        return new Datenstrom(inhalt, "dem Server", laenge, ganz => _ = Task.Run(() =>
        {
            try
            {
                // Mitten in einer Datei lässt sich die Verbindung nicht weiter benutzen.
                if (ganz) { inhalt.Dispose(); konto.Zurueck(z); }
                else z.Dispose();
            }
            catch (Exception) { z.Dispose(); }
        }));
    }, abbruch, behalten: true);

    public Task Schreiben(string pfad, Stream inhalt, CancellationToken abbruch = default) => konto.Mit(async z =>
    {
        if (await z.Schreiben(Pfad(pfad), inhalt, abbruch)) return true;
        await z.OrdnerAnlegen(Pfad(pfad.Contains('/') ? pfad[..pfad.IndexOf('/')] : ""));
        inhalt.Position = 0;
        return await z.Schreiben(Pfad(pfad), inhalt, abbruch) ? true : throw new IOException("Der Server nimmt die Datei nicht an.");
    }, abbruch);

    public Task Umbenennen(string pfad, string neuerName) => konto.Mit(async z =>
    {
        await z.Umbenennen(Pfad(pfad), Pfad(pfad.Contains('/') ? pfad[..(pfad.IndexOf('/') + 1)] + neuerName : neuerName));
        return true;
    });

    public Task Loeschen(string pfad) => konto.Mit(async z => { await z.Loeschen(Pfad(pfad)); return true; });

    private string Pfad(string pfad) => konto.Basis + "/" + ordner + (pfad.Length == 0 ? "" : "/" + pfad);
}
