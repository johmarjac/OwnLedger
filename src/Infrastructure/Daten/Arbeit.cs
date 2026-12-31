using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace OwnLedger.Infrastructure.Daten;

/// <summary>Zugriff innerhalb einer Transaktion. Werte gehen immer als Parameter in die Abfrage, nie als Text.</summary>
internal sealed class Arbeit(SqliteConnection verbindung, SqliteTransaction? transaktion, string geraet)
{
    public int Ausfuehren(string sql, params (string Name, object? Wert)[] werte)
    {
        using var q = Befehl(sql, werte);
        return q.ExecuteNonQuery();
    }

    /// <summary>Fügt eine Zeile ein und liefert ihre Id.</summary>
    public long Einfuegen(string sql, params (string Name, object? Wert)[] werte)
    {
        Ausfuehren(sql, werte);
        return Wert<long>("SELECT last_insert_rowid()");
    }

    public List<T> Liste<T>(string sql, Func<SqliteDataReader, T> lesen, params (string Name, object? Wert)[] werte)
    {
        using var q = Befehl(sql, werte);
        using var r = q.ExecuteReader();
        var liste = new List<T>();
        while (r.Read()) liste.Add(lesen(r));
        return liste;
    }

    public T? Wert<T>(string sql, params (string Name, object? Wert)[] werte)
    {
        using var q = Befehl(sql, werte);
        return q.ExecuteScalar() is { } wert and not DBNull ? (T)wert : default;
    }

    public string? Einstellung(string schluessel) => Wert<string>("SELECT wert FROM einstellung WHERE schluessel=$s", ("$s", schluessel));
    public void Einstellen(string schluessel, string wert) => Ausfuehren("INSERT INTO einstellung VALUES($s,$w) ON CONFLICT DO UPDATE SET wert=$w", ("$s", schluessel), ("$w", wert));

    /// <summary>Hängt einen Eintrag an das Änderungsprotokoll an, dessen Prüfsumme den vorigen Eintrag einschließt.</summary>
    public void Protokollieren(string vorgang, string objekt, object objektId, string inhalt)
    {
        if (transaktion is null) throw new InvalidOperationException("Protokolleinträge entstehen nur zusammen mit einer Änderung.");
        var nr = Wert<long>("SELECT coalesce(max(nr), 0) FROM protokoll") + 1;
        var vorher = Wert<byte[]>("SELECT pruefsumme FROM protokoll WHERE nr=$nr", ("$nr", nr - 1)) ?? [];
        var zeit = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        var id = Convert.ToString(objektId, CultureInfo.InvariantCulture)!;
        Ausfuehren("INSERT INTO protokoll VALUES($nr,$zeit,$geraet,$vorgang,$objekt,$id,$inhalt,$summe)",
            ("$nr", nr), ("$zeit", zeit), ("$geraet", geraet), ("$vorgang", vorgang), ("$objekt", objekt), ("$id", id), ("$inhalt", inhalt),
            ("$summe", Pruefsumme(vorher, nr, zeit, geraet, vorgang, objekt, id, inhalt)));
    }

    /// <summary>SHA-256 über den Vorgänger und alle Felder. Die Längenangaben verhindern, dass sich Felder verschieben lassen.</summary>
    internal static byte[] Pruefsumme(byte[] vorher, long nr, params string[] felder)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> zahl = stackalloc byte[8];
        hash.AppendData(vorher);
        BinaryPrimitives.WriteInt64LittleEndian(zahl, nr);
        hash.AppendData(zahl);
        foreach (var feld in felder)
        {
            var bytes = Encoding.UTF8.GetBytes(feld);
            BinaryPrimitives.WriteInt64LittleEndian(zahl, bytes.Length);
            hash.AppendData(zahl);
            hash.AppendData(bytes);
        }
        return hash.GetHashAndReset();
    }

    private SqliteCommand Befehl(string sql, (string Name, object? Wert)[] werte)
    {
        var q = verbindung.CreateCommand();
        q.Transaction = transaktion;
        q.CommandText = sql;
        foreach (var (name, wert) in werte)
            q.Parameters.AddWithValue(name, wert switch
            {
                null => DBNull.Value,
                DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                DateTimeOffset z => z.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                decimal d => d.ToString(CultureInfo.InvariantCulture),
                bool b => b ? 1L : 0L,
                Guid g => g.ToString("N"),
                Enum e => e.ToString(),
                _ => wert,
            });
        return q;
    }
}
