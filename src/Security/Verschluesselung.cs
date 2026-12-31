using System.Security.Cryptography;
using NSec.Cryptography;
using OwnLedger.Application.Tresor;

namespace OwnLedger.Security;

/// <summary>XChaCha20-Poly1305. Aufbau: Nonce 24 | Geheimtext mit Prüfwert.</summary>
public sealed class Verschluesselung : IVerschluesselung
{
    private static readonly AeadAlgorithm Verfahren = AeadAlgorithm.XChaCha20Poly1305;

    public byte[] Verschluesseln(ReadOnlySpan<byte> klartext, ReadOnlySpan<byte> schluessel, ReadOnlySpan<byte> gebunden)
    {
        using var key = Key.Import(Verfahren, schluessel, KeyBlobFormat.RawSymmetricKey);
        var ergebnis = new byte[Verfahren.NonceSize + klartext.Length + Verfahren.TagSize];
        RandomNumberGenerator.Fill(ergebnis.AsSpan(0, Verfahren.NonceSize));
        Verfahren.Encrypt(key, ergebnis.AsSpan(0, Verfahren.NonceSize), gebunden, klartext, ergebnis.AsSpan(Verfahren.NonceSize));
        return ergebnis;
    }

    public byte[]? Entschluesseln(ReadOnlySpan<byte> daten, ReadOnlySpan<byte> schluessel, ReadOnlySpan<byte> gebunden)
    {
        if (daten.Length < Verfahren.NonceSize + Verfahren.TagSize) return null;
        using var key = Key.Import(Verfahren, schluessel, KeyBlobFormat.RawSymmetricKey);
        return Verfahren.Decrypt(key, daten[..Verfahren.NonceSize], gebunden, daten[Verfahren.NonceSize..]);
    }
}
