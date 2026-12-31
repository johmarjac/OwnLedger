using Microsoft.Data.Sqlite;

namespace Prototyp.Dienste;

public sealed record Buchung(long Id, DateOnly Datum, string Beschreibung, string Kategorie, long Cent)
{
    public string DatumText => Datum.ToString("dd.MM.yyyy");
    public bool IstAusgabe => Cent < 0;
    public string Betrag => Geld.Text(Cent);
}

public sealed class Datenbank(string pfad, byte[] schluessel)
{
    public static readonly string[] Kategorien = ["Dienstleistung", "Warenverkauf", "Material", "Fahrtkosten", "Büro", "Software"];

    static Datenbank() => SQLitePCL.Batteries_V2.Init();

    private SqliteConnection Oeffnen()
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = pfad, Pooling = false }.ToString());
        try
        {
            c.Open();
            Ausfuehren(c, $"PRAGMA cipher='chacha20'; PRAGMA key=\"raw:{Convert.ToHexString(schluessel)}\";");
            Ausfuehren(c, "CREATE TABLE IF NOT EXISTS buchung(id INTEGER PRIMARY KEY, datum TEXT NOT NULL, beschreibung TEXT NOT NULL, kategorie TEXT NOT NULL, cent INTEGER NOT NULL)");
            return c;
        }
        catch { c.Dispose(); throw; }
    }

    private static void Ausfuehren(SqliteConnection c, string sql)
    {
        using var q = c.CreateCommand();
        q.CommandText = sql;
        q.ExecuteNonQuery();
    }

    public void TestdatenAnlegen(int anzahl)
    {
        var zufall = new Random(1);
        var start = new DateOnly(2026, 12, 31);
        Einfuegen(Enumerable.Range(1, anzahl).Select(i =>
        {
            var k = zufall.Next(Kategorien.Length);
            var cent = zufall.NextInt64(100, 500_000);
            return new Buchung(0, start.AddDays(-zufall.Next(730)), $"Testbuchung {i}", Kategorien[k], k < 2 ? cent : -cent);
        }));
    }

    public void Einfuegen(IEnumerable<Buchung> buchungen)
    {
        using var c = Oeffnen();
        using var t = c.BeginTransaction();
        using var q = c.CreateCommand();
        q.Transaction = t;
        q.CommandText = "INSERT INTO buchung(datum,beschreibung,kategorie,cent) VALUES($d,$b,$k,$c)";
        var d = q.Parameters.Add("$d", SqliteType.Text);
        var b = q.Parameters.Add("$b", SqliteType.Text);
        var k = q.Parameters.Add("$k", SqliteType.Text);
        var ct = q.Parameters.Add("$c", SqliteType.Integer);
        foreach (var x in buchungen)
        {
            (d.Value, b.Value, k.Value, ct.Value) = (x.Datum.ToString("yyyy-MM-dd"), x.Beschreibung, x.Kategorie, x.Cent);
            q.ExecuteNonQuery();
        }
        t.Commit();
    }

    public List<Buchung> Alle()
    {
        using var c = Oeffnen();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT id,datum,beschreibung,kategorie,cent FROM buchung ORDER BY datum DESC, id DESC";
        using var r = q.ExecuteReader();
        var liste = new List<Buchung>();
        while (r.Read())
            liste.Add(new(r.GetInt64(0), DateOnly.ParseExact(r.GetString(1), "yyyy-MM-dd"), r.GetString(2), r.GetString(3), r.GetInt64(4)));
        return liste;
    }
}
