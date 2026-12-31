namespace OwnLedger.Application.Tresor;

/// <summary>Authentifizierte Verschlüsselung einzelner Dateien.</summary>
public interface IVerschluesselung
{
    /// <param name="gebunden">Unverschlüsselter Zusatz, zum Beispiel die Kennung. Er muss beim Entschlüsseln gleich sein.</param>
    byte[] Verschluesseln(ReadOnlySpan<byte> klartext, ReadOnlySpan<byte> schluessel, ReadOnlySpan<byte> gebunden);

    /// <summary>Liefert null, wenn die Daten verändert wurden oder der Schlüssel nicht passt.</summary>
    byte[]? Entschluesseln(ReadOnlySpan<byte> daten, ReadOnlySpan<byte> schluessel, ReadOnlySpan<byte> gebunden);
}
