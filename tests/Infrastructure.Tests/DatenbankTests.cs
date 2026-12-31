using System.Diagnostics;
using System.Text;
using Microsoft.Data.Sqlite;
using OwnLedger.Application;
using OwnLedger.Application.Tresor;
using OwnLedger.Infrastructure.Daten;

namespace OwnLedger.Infrastructure.Tests;

public sealed class DatenbankTests : IDisposable
{
    private readonly string _ordner = Directory.CreateTempSubdirectory("ownledger").FullName;
    private readonly Datenschluessel _schluessel = Datenschluessel.Zufaellig();

    private string Pfad => Path.Combine(_ordner, "buch.db");

    public void Dispose() => Directory.Delete(_ordner, true);

    private Datenbank Offen(string? pfad = null)
    {
        var datenbank = new Datenbank();
        datenbank.Oeffnen(pfad ?? Pfad, _schluessel, "Testgerät");
        return datenbank;
    }

    [Fact]
    public void KeinKlartextInDerDatei()
    {
        using (var datenbank = Offen())
            datenbank.Schreiben(a => a.Protokollieren("angelegt", "kunde", 1, "GEHEIMERKUNDE"));
        var inhalt = File.ReadAllBytes(Pfad);
        Assert.True(inhalt.Length > 4096);
        Assert.Equal(-1, inhalt.AsSpan().IndexOf("GEHEIMERKUNDE"u8));
        Assert.Equal(-1, inhalt.AsSpan().IndexOf("SQLite format"u8));
        Assert.Equal(-1, inhalt.AsSpan().IndexOf("protokoll"u8));
    }

    [Fact]
    public void FalscherSchluesselUndBeschaedigungWerdenGemeldet()
    {
        using (var datenbank = Offen()) datenbank.Schreiben(a => a.Protokollieren("angelegt", "kunde", 1, new string('x', 50_000)));
        using var fremd = new Datenbank();
        Assert.Throws<DatenbankException>(() => fremd.Oeffnen(Pfad, Datenschluessel.Zufaellig(), "x"));
        Assert.False(fremd.IstOffen);
        var bytes = File.ReadAllBytes(Pfad);
        bytes[bytes.Length / 2] ^= 1;
        File.WriteAllBytes(Pfad, bytes);
        using var kaputt = Offen();
        Assert.NotEmpty(kaputt.Pruefen());
    }

    [Fact]
    public void FehlerMachtAlleAenderungenRueckgaengig()
    {
        using var datenbank = Offen();
        var meldungen = 0;
        datenbank.Geaendert += (_, _) => meldungen++;
        Assert.Throws<InvalidOperationException>(() => datenbank.Schreiben(a =>
        {
            a.Protokollieren("angelegt", "kunde", 1, "{}");
            datenbank.Schreiben(b => b.Protokollieren("angelegt", "kunde", 2, "{}"));
            throw new InvalidOperationException();
        }));
        Assert.Empty(new Aenderungsprotokoll(datenbank).Lesen());
        datenbank.Schreiben(a => a.Protokollieren("angelegt", "kunde", 1, "{}"));
        Assert.Single(new Aenderungsprotokoll(datenbank).Lesen());
        Assert.Equal(1, meldungen);
    }

    [Fact]
    public void ProtokollIstUnveraenderlichUndManipulationFaelltAuf()
    {
        using (var datenbank = Offen())
        {
            for (var i = 1; i <= 5; i++) datenbank.Schreiben(a => a.Protokollieren("angelegt", "kunde", i, "{}"));
            Assert.Null(new Aenderungsprotokoll(datenbank).ErsterFehler());
            Assert.Equal("Das Änderungsprotokoll ist unveränderlich.",
                Assert.Throws<FachlicherFehler>(() => datenbank.Schreiben(a => a.Ausfuehren("UPDATE protokoll SET inhalt='x' WHERE nr=3"))).Message);
            Assert.Throws<FachlicherFehler>(() => datenbank.Schreiben(a => a.Ausfuehren("DELETE FROM protokoll WHERE nr=5")));
        }
        // Jemand mit dem Schlüssel umgeht die Trigger.
        foreach (var (sql, fehler) in new[] { ("UPDATE protokoll SET inhalt='{\"x\":1}' WHERE nr=3", 3L), ("DELETE FROM protokoll WHERE nr=2", 2L), ("UPDATE protokoll SET geraet='a', zeit=zeit||'b' WHERE nr=1", 1L) })
        {
            var kopie = Path.Combine(_ordner, fehler + ".db");
            File.Copy(Pfad, kopie);
            using var datenbank = Offen(kopie);
            datenbank.Schreiben(a => { a.Ausfuehren("DROP TRIGGER protokoll_fest_1; DROP TRIGGER protokoll_fest_2"); a.Ausfuehren(sql); });
            Assert.Equal(fehler, new Aenderungsprotokoll(datenbank).ErsterFehler());
        }
    }

    [Fact]
    public void MigrationBehaeltDatenUndNeuereStaendeWerdenAbgelehnt()
    {
        using (var alt = Offen()) alt.Schreiben(a => a.Protokollieren("angelegt", "kunde", 1, "alt"));
        using (var neu = new Datenbank([.. Migrationen.Alle, "CREATE TABLE neu(id INTEGER PRIMARY KEY) STRICT; INSERT INTO neu VALUES(7);"]))
        {
            neu.Oeffnen(Pfad, _schluessel, "x");
            Assert.Equal(7, neu.Lesen(a => a.Wert<long>("SELECT id FROM neu")));
            Assert.Equal("alt", Assert.Single(new Aenderungsprotokoll(neu).Lesen()).Inhalt);
        }
        Assert.Contains("neueren Version", Assert.Throws<DatenbankException>(() => Offen()).Message);
    }

    [Fact]
    public void FehlgeschlageneMigrationLaesstAltenStandStehen()
    {
        using (Offen()) { }
        using var kaputt = new Datenbank([.. Migrationen.Alle, "CREATE TABLE halb(id INTEGER) STRICT; UNSINN;"]);
        Assert.Throws<DatenbankException>(() => kaputt.Oeffnen(Pfad, _schluessel, "x"));
        using var wieder = Offen();
        Assert.Equal(0, wieder.Lesen(a => a.Wert<long>("SELECT count(*) FROM sqlite_schema WHERE name='halb'")));
    }

    [Fact]
    public void KopieIstVollstaendigUndVerschluesselt()
    {
        var ziel = Path.Combine(_ordner, "kopie.db");
        using (var datenbank = Offen())
        {
            datenbank.Schreiben(a => a.Protokollieren("angelegt", "kunde", 1, "inhalt"));
            datenbank.KopieSchreiben(ziel);
            datenbank.Schreiben(a => a.Protokollieren("angelegt", "kunde", 2, "danach"));
        }
        using var kopie = Offen(ziel);
        Assert.Equal("inhalt", Assert.Single(new Aenderungsprotokoll(kopie).Lesen()).Inhalt);
        Assert.Empty(kopie.Pruefen());
    }

    /// <summary>Beendet einen schreibenden Prozess hart und prüft, dass jede bestätigte Änderung vollständig vorhanden ist.</summary>
    [Fact]
    public void AbsturzBeimSchreibenBeschaedigtNichts()
    {
        var schluessel = Convert.ToHexString(_schluessel.Kopie());
        for (var runde = 0; runde < 4; runde++)
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardOutput = true, RedirectStandardError = true };
            if (Path.GetFileNameWithoutExtension(Environment.ProcessPath)! is "dotnet" or "testhost") start.FileName = Path.ChangeExtension(typeof(DatenbankTests).Assembly.Location, OperatingSystem.IsWindows() ? ".exe" : null);
            start.Environment["OWNLEDGER_SCHREIBER"] = Pfad + "|" + schluessel;
            using var prozess = Process.Start(start)!;
            long bestaetigt = 0;
            var ende = DateTime.UtcNow.AddMilliseconds(400 + runde * 170);
            while (DateTime.UtcNow < ende || bestaetigt == 0)
                bestaetigt = long.Parse(prozess.StandardOutput.ReadLine() ?? throw new InvalidOperationException(prozess.StandardError.ReadToEnd()));
            prozess.Kill();
            while (prozess.StandardOutput.ReadLine() is { } zeile) if (long.TryParse(zeile, out var nr)) bestaetigt = nr;
            prozess.WaitForExit();

            using var datenbank = Offen();
            Assert.Empty(datenbank.Pruefen());
            Assert.Null(new Aenderungsprotokoll(datenbank).ErsterFehler());
            var anzahl = datenbank.Lesen(a => a.Wert<long>("SELECT count(*) FROM protokoll"));
            Assert.True(anzahl >= bestaetigt, $"bestätigt {bestaetigt}, vorhanden {anzahl}");
            Assert.Equal(0, anzahl % 10);
        }
    }
}

/// <summary>Zweites Leben der Testdatei als schreibender Prozess für den Absturztest.</summary>
internal static class Schreiber
{
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Start()
    {
        if (Environment.GetEnvironmentVariable("OWNLEDGER_SCHREIBER") is not { } auftrag) return;
        var teile = auftrag.Split('|');
        using var datenbank = new Datenbank();
        datenbank.Oeffnen(teile[0], new Datenschluessel(Convert.FromHexString(teile[1])), "Schreiber");
        while (true)
        {
            datenbank.Schreiben(a => { for (var i = 0; i < 10; i++) a.Protokollieren("angelegt", "kunde", i, new string('y', 3000)); });
            Console.Out.WriteLine(datenbank.Lesen(a => a.Wert<long>("SELECT count(*) FROM protokoll")));
            Console.Out.Flush();
        }
    }
}
