using System.Security.Cryptography;
using OwnLedger.Application;
using OwnLedger.Application.Tresor;

namespace OwnLedger.Storage;

public sealed class Belegspeicher(IVerschluesselung verschluesselung) : IBelegspeicher
{
    private string? _ordner;
    private byte[]? _schluessel;

    internal void Binden(string ordner, Datenschluessel schluessel)
    {
        Directory.CreateDirectory(ordner);
        foreach (var rest in Directory.GetFiles(ordner, "*.neu")) File.Delete(rest);
        (_ordner, _schluessel) = (ordner, schluessel.Ableiten("beleg"));
    }

    internal void Loesen()
    {
        if (_schluessel is not null) CryptographicOperations.ZeroMemory(_schluessel);
        (_ordner, _schluessel) = (null, null);
    }

    public Belegablage Ablegen(byte[] original)
    {
        if (original.Length == 0) throw new FachlicherFehler("Die Datei ist leer.");
        var id = Guid.NewGuid();
        var pfad = Pfad(id);
        Dateien.Ersetzen(pfad, verschluesselung.Verschluesseln(original, Schluessel, id.ToByteArray()));
        return new(id, Convert.ToHexString(SHA256.HashData(original)), original.Length);
    }

    public byte[] Lesen(Guid id, string pruefsumme)
    {
        var pfad = Pfad(id);
        if (!File.Exists(pfad)) throw new BelegFehltException();
        var klar = verschluesselung.Entschluesseln(File.ReadAllBytes(pfad), Schluessel, id.ToByteArray());
        return klar is not null && Convert.ToHexString(SHA256.HashData(klar)) == pruefsumme ? klar : throw new BelegBeschaedigtException();
    }

    public Belegpruefung Pruefen(IReadOnlyDictionary<Guid, string> erwartet)
    {
        List<Guid> fehlend = [], beschaedigt = [];
        foreach (var (id, summe) in erwartet)
            try { Lesen(id, summe); }
            catch (BelegFehltException) { fehlend.Add(id); }
            catch (BelegBeschaedigtException) { beschaedigt.Add(id); }
        var verwaist = Dateien.Belege(Ordner).Where(id => !erwartet.ContainsKey(id)).ToList();
        return new(fehlend, beschaedigt, verwaist);
    }

    public void Loeschen(Guid id) => File.Delete(Pfad(id));

    private string Ordner => _ordner ?? throw new InvalidOperationException("Der Tresor ist gesperrt.");
    private byte[] Schluessel => _schluessel ?? throw new InvalidOperationException("Der Tresor ist gesperrt.");
    private string Pfad(Guid id) => Path.Combine(Ordner, Dateien.Belegname(id));
}
