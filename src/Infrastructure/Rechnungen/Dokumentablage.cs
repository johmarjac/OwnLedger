using OwnLedger.Application.Tresor;
using OwnLedger.Application.Buchen;
using OwnLedger.Domain.Buchen;
using OwnLedger.Infrastructure.Buchen;
using OwnLedger.Infrastructure.Daten;

namespace OwnLedger.Infrastructure.Rechnungen;

/// <summary>Legt ein eigenes PDF zusammen mit seinem Eintrag ab. Scheitert der Eintrag, bleibt auch keine Datei zurück.</summary>
internal static class Dokumentablage
{
    /// <param name="eintragen">Liefert das PDF, seinen Namen, Tag und Empfänger und den Eintrag, der auf den abgelegten Beleg verweist.</param>
    public static long Ablegen(Datenbank datenbank, IBelegspeicher speicher, DateTimeOffset zeit, Func<Arbeit, (byte[] Pdf, string Name, DateOnly Tag, string Notiz, Func<Guid, long> Eintrag)> eintragen)
    {
        Guid? datei = null;
        try
        {
            return datenbank.Schreiben(a =>
            {
                var (pdf, name, tag, notiz, eintrag) = eintragen(a);
                var ablage = speicher.Ablegen(pdf);
                datei = ablage.Id;
                Belegverwaltung.Eintragen(a, new Beleg(ablage.Id, name + ".pdf", "application/pdf", ablage.Groesse, ablage.Pruefsumme, zeit, tag, notiz, []));
                return eintrag(ablage.Id);
            });
        }
        catch
        {
            if (datei is { } waise) speicher.Loeschen(waise);
            throw;
        }
    }

    /// <param name="tabelle">Fester Tabellenname aus dem Programm, nie eine Eingabe.</param>
    public static byte[] Lesen(Datenbank datenbank, IBelegspeicher speicher, string tabelle, long id)
    {
        var (beleg, summe) = datenbank.Lesen(a => a.Liste($"SELECT b.id, b.pruefsumme FROM beleg b JOIN {tabelle} x ON x.beleg_id=b.id WHERE x.id=$id", r => (Guid.Parse(r.GetString(0)), r.GetString(1)), ("$id", id))).Single();
        return speicher.Lesen(beleg, summe);
    }
}
