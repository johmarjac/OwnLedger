using System.Security.Cryptography;
using NSec.Cryptography;

namespace Prototyp.Dienste;

public static class Krypto
{
    public const int SpeicherKiB = 64 * 1024;
    public const int Durchlaeufe = 3;

    private static readonly AeadAlgorithm Verfahren = AeadAlgorithm.XChaCha20Poly1305;

    public static byte[] Ableiten(string passwort, byte[] salt) =>
        PasswordBasedKeyDerivationAlgorithm
            .Argon2id(new Argon2Parameters { DegreeOfParallelism = 1, MemorySize = SpeicherKiB, NumberOfPasses = Durchlaeufe })
            .DeriveBytes(passwort, salt, 32);

    public static byte[] Verschluesseln(byte[] klartext, byte[] schluessel)
    {
        using var key = Key.Import(Verfahren, schluessel, KeyBlobFormat.RawSymmetricKey);
        var nonce = RandomNumberGenerator.GetBytes(Verfahren.NonceSize);
        return [.. nonce, .. Verfahren.Encrypt(key, nonce, default, klartext)];
    }

    public static byte[] Entschluesseln(byte[] daten, byte[] schluessel)
    {
        using var key = Key.Import(Verfahren, schluessel, KeyBlobFormat.RawSymmetricKey);
        return Verfahren.Decrypt(key, daten.AsSpan(0, Verfahren.NonceSize), default, daten.AsSpan(Verfahren.NonceSize))
               ?? throw new CryptographicException("Daten verändert oder falscher Schlüssel.");
    }
}
