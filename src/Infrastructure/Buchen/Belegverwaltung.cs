using System.Security.Cryptography;
using OwnLedger.Application;
using OwnLedger.Application.Buchen;
using OwnLedger.Application.Tresor;
using OwnLedger.Infrastructure.Daten;

namespace OwnLedger.Infrastructure.Buchen;

public sealed class Belegverwaltung(Datenbank datenbank, IBelegspeicher speicher) : IBelege
{
    private const string Abfrage = "SELECT id, name, typ, groesse, pruefsumme, hinzugefuegt, datum, notiz, EXISTS(SELECT 1 FROM eigenes_dokument e WHERE e.beleg_id=beleg.id) FROM beleg";

    public IReadOnlyList<Beleg> Suchen(string suche = "", bool nurOhneBuchung = false)
    {
        var texte = string.IsNullOrWhiteSpace(suche) ? [] : datenbank.Lesen(a => a.Liste("SELECT beleg_id, text FROM beleg_text", r => (Id: Guid.Parse(r.GetString(0)), Text: r.GetString(1)))).ToDictionary(t => t.Id, t => t.Text);
        return [.. datenbank.Lesen(a => Lesen(a, Abfrage + " ORDER BY coalesce(datum, hinzugefuegt) DESC, id"))
            .Where(b => (!nurOhneBuchung || (b.Buchungen.Count == 0 && !b.IstRechnung)) && Suchtext.Passt(suche, b.Name, b.Notiz, b.Datum?.ToString("dd.MM.yyyy", null) ?? "", texte.GetValueOrDefault(b.Id) ?? ""))];
    }

    public IReadOnlyList<Beleg> ZuBuchung(long buchungId) => datenbank.Lesen(a => Lesen(a, Abfrage + " WHERE id IN (SELECT beleg_id FROM beleg_buchung WHERE buchung_id=$b) ORDER BY hinzugefuegt", ("$b", buchungId)));

    public Beleg Aufnehmen(string dateiname, byte[] inhalt)
    {
        var typ = Typ(inhalt) ?? throw new FachlicherFehler($"„{dateiname}“ ist kein PDF, Bild (JPG, PNG, WebP) oder XML.");
        var summe = Convert.ToHexString(SHA256.HashData(inhalt));
        if (datenbank.Lesen(a => Lesen(a, Abfrage + " WHERE pruefsumme=$s", ("$s", summe))).FirstOrDefault() is { } vorhanden) return vorhanden;
        // Erst die Datei, dann der Eintrag: ein Abbruch hinterlässt höchstens eine verwaiste Datei, nie einen Eintrag ohne Beleg.
        var ablage = speicher.Ablegen(inhalt);
        var beleg = new Beleg(ablage.Id, string.IsNullOrWhiteSpace(dateiname) ? "Beleg" : dateiname.Trim(), typ, ablage.Groesse, ablage.Pruefsumme, DateTimeOffset.UtcNow, null, "", []);
        try
        {
            datenbank.Schreiben(a => Eintragen(a, beleg));
        }
        catch
        {
            speicher.Loeschen(ablage.Id);
            throw;
        }
        return beleg;
    }

    internal static void Eintragen(Arbeit a, Beleg beleg)
    {
        a.Ausfuehren("INSERT INTO beleg VALUES($id,$name,$typ,$groesse,$summe,$zeit,$datum,$notiz)",
            ("$id", beleg.Id), ("$name", beleg.Name), ("$typ", beleg.Typ), ("$groesse", beleg.Groesse), ("$summe", beleg.Pruefsumme), ("$zeit", beleg.Hinzugefuegt), ("$datum", beleg.Datum), ("$notiz", beleg.Notiz));
        a.Protokollieren("aufgenommen", "beleg", beleg.Id.ToString("N"), Werte.AlsJson(beleg));
    }

    public bool Vorhanden(Beleg beleg) => speicher.Vorhanden(beleg.Id);

    public byte[] Inhalt(Beleg beleg) => speicher.Lesen(beleg.Id, beleg.Pruefsumme);

    public void Beschreiben(Guid id, string name, DateOnly? datum, string notiz) => datenbank.Schreiben(a =>
    {
        if (string.IsNullOrWhiteSpace(name)) throw new FachlicherFehler("Bitte gib dem Beleg einen Namen.");
        a.Ausfuehren("UPDATE beleg SET name=$n, datum=$d, notiz=$t WHERE id=$id", ("$n", name.Trim()), ("$d", datum), ("$t", notiz), ("$id", id));
        a.Protokollieren("beschrieben", "beleg", id.ToString("N"), Werte.AlsJson(new { name, datum, notiz }));
    });

    public void Zuordnen(Guid id, long buchungId) => datenbank.Schreiben(a =>
    {
        if (a.Ausfuehren("INSERT OR IGNORE INTO beleg_buchung VALUES($id,$b)", ("$id", id), ("$b", buchungId)) > 0)
            a.Protokollieren("zugeordnet", "beleg", id.ToString("N"), $"Buchung {buchungId}");
    });

    public void Loesen(Guid id, long buchungId) => datenbank.Schreiben(a =>
    {
        if (a.Ausfuehren("DELETE FROM beleg_buchung WHERE beleg_id=$id AND buchung_id=$b", ("$id", id), ("$b", buchungId)) > 0)
            a.Protokollieren("gelöst", "beleg", id.ToString("N"), $"Buchung {buchungId}");
    });

    // Die verschlüsselte Datei bleibt liegen: Ältere Sicherungen verweisen noch auf sie.
    public void Loeschen(Guid id) => datenbank.Schreiben(a =>
    {
        if (a.Wert<long>("SELECT count(*) FROM beleg_buchung WHERE beleg_id=$id", ("$id", id)) > 0) throw new FachlicherFehler("Der Beleg gehört noch zu einer Buchung.");
        if (a.Wert<long>("SELECT count(*) FROM eigenes_dokument WHERE beleg_id=$id", ("$id", id)) > 0) throw new FachlicherFehler("Das ist das Original eines eigenen Schreibens, zum Beispiel einer Rechnung. Es bleibt erhalten.");
        a.Ausfuehren("DELETE FROM beleg WHERE id=$id", ("$id", id));
        a.Protokollieren("gelöscht", "beleg", id.ToString("N"), "");
    });

    /// <summary>Der Inhalt entscheidet, nicht die Dateiendung.</summary>
    internal static string? Typ(byte[] d)
    {
        if (d.AsSpan().StartsWith("%PDF-"u8)) return "application/pdf";
        if (d.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])) return "image/jpeg";
        if (d.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47])) return "image/png";
        if (d.Length > 12 && d.AsSpan().StartsWith("RIFF"u8) && d.AsSpan(8, 4).SequenceEqual("WEBP"u8)) return "image/webp";
        var anfang = d.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? d.AsSpan(3) : d;
        return anfang.TrimStart(" \r\n\t"u8).StartsWith("<?xml"u8) ? "application/xml" : null;
    }

    private static List<Beleg> Lesen(Arbeit a, string sql, params (string, object?)[] werte)
    {
        var zuordnung = a.Liste("SELECT beleg_id, buchung_id FROM beleg_buchung", r => (r.GetString(0), r.GetInt64(1))).ToLookup(z => z.Item1, z => z.Item2);
        return a.Liste(sql, r => new Beleg(Guid.Parse(r.GetString(0)), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetString(4), r.Zeit(5), r.TagOderNull(6), r.GetString(7), [.. zuordnung[r.GetString(0)]], r.Ja(8)), werte);
    }
}
