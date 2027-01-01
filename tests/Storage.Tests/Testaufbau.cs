using OwnLedger.Application;
using OwnLedger.Application.Tresor;
using OwnLedger.Infrastructure.Daten;
using OwnLedger.Security;

namespace OwnLedger.Storage.Tests;

/// <summary>Ein Gerät mit eigenem Datenordner. Mehrere Geräte teilen sich einen Speicherort.</summary>
internal sealed class Testgeraet : IDisposable
{
    public const string Passwort = "Testpasswort 1";

    public Testgeraet(string name, ISpeicherort? ort = null, TimeProvider? uhr = null, ISpeicherortAnbieter? anbieter = null)
    {
        Ordner = Directory.CreateTempSubdirectory("ownledger").FullName;
        Belege = new Belegspeicher(new Verschluesselung(), uhr);
        Datenbank = new Datenbank();
        var einstellungen = new GeraeteEinstellungen(new Datenordner(Ordner));
        einstellungen.Schreiben("geraet.name", name);
        Tresor = new Tresordienst(new Datenordner(Ordner), new Schluesselverwaltung(new Argon2Aufwand(64, 1)), Datenbank, Belege, anbieter ?? new Anbieter(ort), einstellungen, uhr ?? TimeProvider.System);
    }

    public string Ordner { get; }
    public Datenbank Datenbank { get; }
    public Belegspeicher Belege { get; }
    public Tresordienst Tresor { get; }

    public void Buchen(string text) => Datenbank.Schreiben(a => a.Protokollieren("angelegt", "test", 1, text));

    public string[] Texte() => [.. new Aenderungsprotokoll(Datenbank).Lesen().Select(e => e.Inhalt).Reverse()];

    public void Dispose()
    {
        Tresor.Dispose();
        Directory.Delete(Ordner, true);
    }

    private sealed class Anbieter(ISpeicherort? ort) : ISpeicherortAnbieter
    {
        public Task<ISpeicherort?> Oeffnen(string kennung) => Task.FromResult(ort);
    }
}

/// <summary>Speicherort, der nach einer Anzahl von Schreibschritten ausfällt und dabei auch halbe Dateien hinterlässt.</summary>
internal sealed class Wackelkontakt(ISpeicherort ziel) : ISpeicherort
{
    public int SchritteBisAusfall { get; set; } = int.MaxValue;
    public bool HalbeDatei { get; set; }
    public bool UmbenennenNichtAtomar { get; set; }
    /// <summary>Läuft einmal, nachdem die neue Datei hochgeladen ist, aber bevor sie gilt.</summary>
    public Func<Task>? NachSchreiben { get; set; }

    /// <summary>Läuft einmal, während der Abgleich den fremden Stand liest.</summary>
    public Action? BeimLesen { get; set; }
    public int Belegabfragen { get; private set; }
    public int Gelesen { get; private set; }
    public bool Offline { get; set; }

    public string Name => ziel.Name;
    public Task<bool> Erreichbar() => Offline ? Task.FromResult(false) : ziel.Erreichbar();
    public Task<IReadOnlyList<string>> Auflisten(string ordner)
    {
        if (ordner == "belege") Belegabfragen++;
        return ziel.Auflisten(ordner);
    }

    public Task<IReadOnlyDictionary<string, long>> Groessen(string ordner)
    {
        Belegabfragen++;
        return Offline ? throw new IOException("Verbindung verloren") : ziel.Groessen(ordner);
    }

    public Task<Stream?> Lesen(string pfad)
    {
        if (Offline) throw new IOException("Verbindung verloren");
        if (pfad.StartsWith("belege", StringComparison.Ordinal)) Gelesen++;
        else if (BeimLesen is { } aktion) { BeimLesen = null; aktion(); }
        return ziel.Lesen(pfad);
    }

    public async Task Schreiben(string pfad, Stream inhalt)
    {
        if (Ausfall())
        {
            if (HalbeDatei)
            {
                var halb = new byte[inhalt.Length / 2];
                await inhalt.ReadExactlyAsync(halb);
                await ziel.Schreiben(pfad, new MemoryStream(halb));
            }
            throw new IOException("Verbindung verloren");
        }
        await ziel.Schreiben(pfad, inhalt);
        if (NachSchreiben is { } danach && !pfad.StartsWith("belege", StringComparison.Ordinal)) { NachSchreiben = null; await danach(); }
    }

    public async Task Umbenennen(string pfad, string neuerName)
    {
        var ausfall = Ausfall();
        // Wie bei Android: das Ziel verschwindet, bevor die neue Datei seinen Namen bekommt.
        if (ausfall && UmbenennenNichtAtomar) await ziel.Loeschen(pfad.Contains('/') ? pfad[..(pfad.IndexOf('/') + 1)] + neuerName : neuerName);
        if (ausfall) throw new IOException("Verbindung verloren");
        await ziel.Umbenennen(pfad, neuerName);
    }

    public Task Loeschen(string pfad) => ziel.Loeschen(pfad);

    private bool Ausfall() => SchritteBisAusfall-- <= 0;
}

internal sealed class Testuhr(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Jetzt { get; set; } = start;
    public override DateTimeOffset GetUtcNow() => Jetzt;
}
