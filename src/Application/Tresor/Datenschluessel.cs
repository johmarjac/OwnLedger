using System.Security.Cryptography;
using System.Text;

namespace OwnLedger.Application.Tresor;

/// <summary>
/// Zufälliger Schlüssel eines Tresors. Er wird nie direkt verwendet, sondern nur über abgeleitete
/// Schlüssel je Zweck, damit Datenbank, Belege und Prüfsummen nie denselben Schlüssel teilen.
/// </summary>
public sealed class Datenschluessel : IDisposable
{
    public const int Laenge = 32;

    private readonly byte[] _bytes;
    private bool _geloescht;

    /// <summary>Übernimmt das Feld und löscht es beim Verwerfen.</summary>
    public Datenschluessel(byte[] bytes)
    {
        if (bytes.Length != Laenge) throw new ArgumentException("Der Datenschlüssel muss 32 Byte lang sein.", nameof(bytes));
        _bytes = bytes;
    }

    public static Datenschluessel Zufaellig() => new(RandomNumberGenerator.GetBytes(Laenge));

    public byte[] Ableiten(string zweck)
    {
        ObjectDisposedException.ThrowIf(_geloescht, this);
        return HKDF.DeriveKey(HashAlgorithmName.SHA256, _bytes, Laenge, info: Encoding.UTF8.GetBytes("OwnLedger/" + zweck));
    }

    /// <summary>Kopie der Rohdaten, nur zum Verpacken gedacht. Der Aufrufer löscht sie.</summary>
    public byte[] Kopie()
    {
        ObjectDisposedException.ThrowIf(_geloescht, this);
        return [.. _bytes];
    }

    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(_bytes);
        _geloescht = true;
    }

    public override string ToString() => "Datenschlüssel (verborgen)";
}
