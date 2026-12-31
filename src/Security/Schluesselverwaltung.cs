using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using NSec.Cryptography;
using OwnLedger.Application.Tresor;

namespace OwnLedger.Security;

/// <summary>Aufwand der Schlüsselableitung. Steht im Kopf, damit er später erhöht werden kann.</summary>
public sealed record Argon2Aufwand(int SpeicherKiB, int Durchlaeufe)
{
    public static readonly Argon2Aufwand Standard = new(128 * 1024, 3);
}

/// <remarks>
/// Aufbau des Kopfs (feste Länge, Zahlen little-endian):
/// Kennung 8 | Version 1 | Tresor-ID 16 | Passwort-Fach | Wiederherstellungs-Fach | HMAC-SHA256 32.
/// Ein Fach: Speicher KiB 4 | Durchläufe 4 | Salt 16 | Nonce 24 | verpackter Schlüssel 32 + 16.
/// Jedes Fach ist an Version, Tresor-ID und seine eigenen Parameter gebunden, der HMAC schützt den ganzen Kopf.
/// </remarks>
public sealed class Schluesselverwaltung(Argon2Aufwand aufwand) : ISchluesselverwaltung
{
    private static readonly AeadAlgorithm Verfahren = AeadAlgorithm.XChaCha20Poly1305;

    private const int Anfang = 8 + 1 + 16;
    private const int Offen = 4 + 4 + 16 + 24;
    private const int Fach = Offen + Datenschluessel.Laenge + 16;
    public const int Kopflaenge = Anfang + 2 * Fach + 32;
    private const byte Version = 1;

    private static ReadOnlySpan<byte> Kennung => "OWNLEDGR"u8;

    private enum Art : byte { Passwort = 0, Wiederherstellung = 1 }

    public NeuerSchluesselkopf Erstellen(string passwort)
    {
        PasswortPruefen(passwort);
        var schluessel = Datenschluessel.Zufaellig();
        var wiederherstellung = Wiederherstellungsschluessel.Erzeugen();
        var kopf = new byte[Kopflaenge];
        Kennung.CopyTo(kopf);
        kopf[8] = Version;
        Guid.NewGuid().TryWriteBytes(kopf.AsSpan(9));
        Verpacken(kopf, Art.Passwort, passwort, schluessel);
        Verpacken(kopf, Art.Wiederherstellung, Wiederherstellungsschluessel.Normalisieren(wiederherstellung)!, schluessel);
        Versiegeln(kopf, schluessel);
        return new(kopf, schluessel, wiederherstellung);
    }

    public Datenschluessel OeffnenMitPasswort(ReadOnlySpan<byte> kopf, string passwort) =>
        Oeffnen(kopf, Art.Passwort, passwort, "Das Passwort ist falsch.");

    public Datenschluessel OeffnenMitWiederherstellung(ReadOnlySpan<byte> kopf, string wiederherstellungsschluessel) =>
        Oeffnen(kopf, Art.Wiederherstellung,
            Wiederherstellungsschluessel.Normalisieren(wiederherstellungsschluessel)
                ?? throw new FalscherSchluesselException("Der Wiederherstellungsschlüssel ist unvollständig oder enthält einen Tippfehler."),
            "Der Wiederherstellungsschlüssel gehört nicht zu diesem Tresor.");

    public byte[] PasswortAendern(ReadOnlySpan<byte> kopf, Datenschluessel schluessel, string neuesPasswort)
    {
        PasswortPruefen(neuesPasswort);
        SiegelPruefen(kopf, schluessel);
        var neu = kopf.ToArray();
        Verpacken(neu, Art.Passwort, neuesPasswort, schluessel);
        Versiegeln(neu, schluessel);
        return neu;
    }

    public (byte[] Kopf, string Wiederherstellungsschluessel) WiederherstellungErneuern(ReadOnlySpan<byte> kopf, Datenschluessel schluessel)
    {
        SiegelPruefen(kopf, schluessel);
        var neu = kopf.ToArray();
        var wiederherstellung = Wiederherstellungsschluessel.Erzeugen();
        Verpacken(neu, Art.Wiederherstellung, Wiederherstellungsschluessel.Normalisieren(wiederherstellung)!, schluessel);
        Versiegeln(neu, schluessel);
        return (neu, wiederherstellung);
    }

    public Guid TresorId(ReadOnlySpan<byte> kopf)
    {
        FormPruefen(kopf);
        return new Guid(kopf.Slice(9, 16));
    }

    private static void PasswortPruefen(string passwort)
    {
        if (Passwortregel.Pruefen(passwort) is { } fehler) throw new Application.FachlicherFehler(fehler);
    }

    private static void FormPruefen(ReadOnlySpan<byte> kopf)
    {
        if (kopf.Length != Kopflaenge || !kopf[..8].SequenceEqual(Kennung)) throw new KopfBeschaedigtException("Das ist kein OwnLedger-Tresor, oder die Datei ist beschädigt.");
        if (kopf[8] != Version) throw new KopfBeschaedigtException("Der Tresor stammt aus einer neueren Version von OwnLedger. Bitte aktualisiere die App.");
    }

    private Datenschluessel Oeffnen(ReadOnlySpan<byte> kopf, Art art, string geheimnis, string falsch)
    {
        FormPruefen(kopf);
        var fach = kopf.Slice(Anfang + (int)art * Fach, Fach);
        using var huelle = Ableiten(geheimnis, fach, geprueft: false);
        var klar = new byte[Datenschluessel.Laenge];
        if (!Verfahren.Decrypt(huelle, fach.Slice(24, 24), Gebunden(kopf, art), fach[Offen..], klar)) throw new FalscherSchluesselException(falsch);
        var schluessel = new Datenschluessel(klar);
        try
        {
            SiegelPruefen(kopf, schluessel);
            return schluessel;
        }
        catch
        {
            schluessel.Dispose();
            throw;
        }
    }

    private void Verpacken(byte[] kopf, Art art, string geheimnis, Datenschluessel schluessel)
    {
        var fach = kopf.AsSpan(Anfang + (int)art * Fach, Fach);
        BinaryPrimitives.WriteInt32LittleEndian(fach, aufwand.SpeicherKiB);
        BinaryPrimitives.WriteInt32LittleEndian(fach[4..], aufwand.Durchlaeufe);
        RandomNumberGenerator.Fill(fach.Slice(8, 16 + 24));
        using var huelle = Ableiten(geheimnis, fach, geprueft: true);
        var klar = schluessel.Kopie();
        Verfahren.Encrypt(huelle, fach.Slice(24, 24), Gebunden(kopf, art), klar, fach[Offen..]);
        CryptographicOperations.ZeroMemory(klar);
    }

    private static Key Ableiten(string geheimnis, ReadOnlySpan<byte> fach, bool geprueft)
    {
        var speicher = BinaryPrimitives.ReadInt32LittleEndian(fach);
        var durchlaeufe = BinaryPrimitives.ReadInt32LittleEndian(fach[4..]);
        // Ein veränderter Kopf darf die App nicht zu beliebig viel Speicher oder Rechenzeit zwingen.
        if (!geprueft && (speicher is < 8 or > 1024 * 1024 || durchlaeufe is < 1 or > 20))
            throw new KopfBeschaedigtException("Der Kopf des Tresors ist beschädigt.");
        // Gleiche Zeichen können je nach Gerät unterschiedlich kodiert sein (ä als ein oder zwei Zeichen).
        var passwort = Encoding.UTF8.GetBytes(geheimnis.Normalize(NormalizationForm.FormC));
        try
        {
            return PasswordBasedKeyDerivationAlgorithm
                .Argon2id(new Argon2Parameters { DegreeOfParallelism = 1, MemorySize = speicher, NumberOfPasses = durchlaeufe })
                .DeriveKey(passwort, fach.Slice(8, 16), Verfahren);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwort);
        }
    }

    private static byte[] Gebunden(ReadOnlySpan<byte> kopf, Art art) =>
        [.. kopf[..Anfang], (byte)art, .. kopf.Slice(Anfang + (int)art * Fach, 24)];

    private static byte[] Siegel(ReadOnlySpan<byte> kopf, Datenschluessel schluessel)
    {
        var mac = schluessel.Ableiten("kopf");
        try { return HMACSHA256.HashData(mac, kopf[..^32]); }
        finally { CryptographicOperations.ZeroMemory(mac); }
    }

    private static void Versiegeln(byte[] kopf, Datenschluessel schluessel) => Siegel(kopf, schluessel).CopyTo(kopf, Kopflaenge - 32);

    private static void SiegelPruefen(ReadOnlySpan<byte> kopf, Datenschluessel schluessel)
    {
        FormPruefen(kopf);
        if (!CryptographicOperations.FixedTimeEquals(Siegel(kopf, schluessel), kopf[^32..]))
            throw new KopfBeschaedigtException("Der Kopf des Tresors wurde verändert oder ist beschädigt.");
    }
}
