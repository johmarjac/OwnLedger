using System.Globalization;
using OwnLedger.Application.Tresor;

namespace OwnLedger.Infrastructure.Daten;

public sealed class Aenderungsprotokoll(Datenbank datenbank) : IAenderungsprotokoll
{
    public IReadOnlyList<Protokolleintrag> Lesen(string? objekt = null, string? objektId = null, int hoechstens = 500) =>
        datenbank.Lesen(a => a.Liste(
            "SELECT nr,zeit,geraet,vorgang,objekt,objekt_id,inhalt FROM protokoll WHERE ($o IS NULL OR objekt=$o) AND ($i IS NULL OR objekt_id=$i) ORDER BY nr DESC LIMIT $n",
            r => new Protokolleintrag(r.GetInt64(0), DateTimeOffset.Parse(r.GetString(1), CultureInfo.InvariantCulture), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6)),
            ("$o", objekt), ("$i", objektId), ("$n", hoechstens)));

    public long? ErsterFehler() => datenbank.Lesen<long?>(a =>
    {
        byte[] vorher = [];
        long erwartet = 1;
        foreach (var (nr, felder, summe) in a.Liste("SELECT nr,zeit,geraet,vorgang,objekt,objekt_id,inhalt,pruefsumme FROM protokoll ORDER BY nr",
                     r => (r.GetInt64(0), Enumerable.Range(1, 6).Select(r.GetString).ToArray(), (byte[])r[7])))
        {
            if (nr != erwartet || !Arbeit.Pruefsumme(vorher, nr, felder).AsSpan().SequenceEqual(summe)) return erwartet;
            (vorher, erwartet) = (summe, nr + 1);
        }
        return null;
    });
}
