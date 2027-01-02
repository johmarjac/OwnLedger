using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using OwnLedger.Application;
using OwnLedger.Application.Tresor;

namespace OwnLedger.Infrastructure.Daten;

/// <summary>Eine Verbindung je offenem Tresor. Alle Zugriffe laufen nacheinander.</summary>
public sealed class Datenbank : IDatenbank, IDisposable
{
    private readonly Lock _sperre = new();
    private readonly string[] _migrationen;
    private SqliteConnection? _verbindung;
    private string _geraet = "";
    private Arbeit? _laufend;

    static Datenbank() => SQLitePCL.Batteries_V2.Init();

    public Datenbank() : this(Migrationen.Alle) { }

    internal Datenbank(string[] migrationen) => _migrationen = migrationen;

    public event EventHandler<Aenderung>? Geaendert;

    public bool IstOffen => _verbindung is not null;

    public void Oeffnen(string pfad, Datenschluessel schluessel, string geraet)
    {
        lock (_sperre)
        {
            if (_verbindung is not null) throw new InvalidOperationException("Es ist bereits eine Datenbank geöffnet.");
            var verbindung = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = pfad, Pooling = false }.ToString());
            try
            {
                verbindung.Open();
                Verschluesselung(verbindung, schluessel);
                Ausfuehren(verbindung, "PRAGMA journal_mode=DELETE; PRAGMA synchronous=FULL; PRAGMA foreign_keys=ON; PRAGMA secure_delete=ON; PRAGMA temp_store=MEMORY; PRAGMA trusted_schema=OFF;");
                Migrieren(verbindung);
                _verbindung = verbindung;
                _geraet = geraet;
            }
            catch (SqliteException e)
            {
                verbindung.Dispose();
                throw e.SqliteErrorCode switch
                {
                    26 => new DatenbankException("Die Datenbank ist beschädigt oder gehört zu einem anderen Tresor.", e),
                    5 or 6 => new DatenbankException("Die Datenbank wird gerade von einem anderen Programm benutzt.", e),
                    13 => new DatenbankException("Der Speicherplatz reicht nicht aus.", e),
                    _ => new DatenbankException($"Die Datenbank konnte nicht geöffnet werden (Fehler {e.SqliteErrorCode}).", e),
                };
            }
            catch
            {
                verbindung.Dispose();
                throw;
            }
        }
    }

    public void Schliessen()
    {
        lock (_sperre)
        {
            _verbindung?.Dispose();
            _verbindung = null;
        }
    }

    public void Dispose() => Schliessen();

    public IReadOnlyDictionary<Guid, long> Belege() => Lesen(a => a.Liste("SELECT id, groesse FROM beleg", r => (Id: Guid.Parse(r.GetString(0)), Groesse: r.GetInt64(1)))).ToDictionary(b => b.Id, b => b.Groesse);

    public void KopieSchreiben(string ziel)
    {
        lock (_sperre)
        {
            var verbindung = Offen();
            if (_laufend is not null) throw new InvalidOperationException("Während einer Änderung ist keine Kopie möglich.");
            // Ohne WAL steht nach jeder Transaktion alles in der Datei. Die Lesesperre verhindert Änderungen während des Kopierens.
            using var t = verbindung.BeginTransaction(deferred: true);
            Ausfuehren(verbindung, "SELECT count(*) FROM sqlite_schema", t);
            using (var quelle = new FileStream(verbindung.DataSource, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var kopie = new FileStream(ziel, FileMode.Create, FileAccess.Write))
            {
                quelle.CopyTo(kopie);
                kopie.Flush(flushToDisk: true);
            }
        }
    }

    public IReadOnlyList<string> Pruefen()
    {
        try
        {
            return Lesen(a => a.Liste("PRAGMA integrity_check", r => r.GetString(0)).Where(z => z != "ok")
                .Concat(a.Liste("PRAGMA foreign_key_check", r => $"Verweis ohne Ziel in {r.GetString(0)}")).ToList());
        }
        catch (SqliteException e)
        {
            return [$"Die Datenbank ist beschädigt (Fehler {e.SqliteErrorCode})."];
        }
    }

    internal T Lesen<T>(Func<Arbeit, T> lesen)
    {
        lock (_sperre) return lesen(_laufend ?? new Arbeit(Offen(), null, _geraet));
    }

    /// <summary>
    /// Führt alle Änderungen in einer Transaktion aus: entweder alles oder nichts.
    /// Verschachtelte Aufrufe gehören zur äußeren Transaktion.
    /// </summary>
    internal T Schreiben<T>(Func<Arbeit, T> aendern, bool nebenbei = false)
    {
        T ergebnis;
        lock (_sperre)
        {
            if (_laufend is not null) return aendern(_laufend);
            var verbindung = Offen();
            using var t = verbindung.BeginTransaction();
            _laufend = new Arbeit(verbindung, t, _geraet);
            try
            {
                ergebnis = aendern(_laufend);
                t.Commit();
            }
            catch (SqliteException e) when (e.SqliteErrorCode == 13)
            {
                throw new DatenbankException("Der Speicherplatz reicht nicht aus. Die Änderung wurde nicht gespeichert.", e);
            }
            catch (SqliteException e) when (e.SqliteErrorCode == 19 && e.SqliteExtendedErrorCode == 1811)
            {
                // Meldung eines eigenen Triggers, zum Beispiel bei festgeschriebenen Daten.
                throw new FachlicherFehler(e.Message[(e.Message.IndexOf('\'') + 1)..].TrimEnd('.', '\'') + ".", e);
            }
            finally
            {
                _laufend = null;
            }
        }
        Geaendert?.Invoke(this, new(nebenbei));
        return ergebnis;
    }

    internal void Schreiben(Action<Arbeit> aendern, bool nebenbei = false) => Schreiben(a => { aendern(a); return 0; }, nebenbei);

    private SqliteConnection Offen() => _verbindung ?? throw new InvalidOperationException("Der Tresor ist gesperrt.");

    private static void Verschluesselung(SqliteConnection verbindung, Datenschluessel schluessel)
    {
        var bytes = schluessel.Ableiten("datenbank");
        Ausfuehren(verbindung, $"PRAGMA cipher='chacha20'; PRAGMA key=\"raw:{Convert.ToHexString(bytes)}\";");
        CryptographicOperations.ZeroMemory(bytes);
    }

    private void Migrieren(SqliteConnection verbindung)
    {
        using var q = verbindung.CreateCommand();
        q.CommandText = "PRAGMA user_version";
        var stand = (int)(long)q.ExecuteScalar()!;
        if (stand > _migrationen.Length) throw new DatenbankException("Der Tresor wurde mit einer neueren Version von OwnLedger bearbeitet. Bitte aktualisiere die App.");
        for (; stand < _migrationen.Length; stand++)
        {
            using var t = verbindung.BeginTransaction();
            Ausfuehren(verbindung, _migrationen[stand] + $"\nPRAGMA user_version={stand + 1};", t);
            t.Commit();
        }
    }

    private static void Ausfuehren(SqliteConnection verbindung, string sql, SqliteTransaction? t = null)
    {
        using var q = verbindung.CreateCommand();
        q.Transaction = t;
        q.CommandText = sql;
        q.ExecuteNonQuery();
    }
}
