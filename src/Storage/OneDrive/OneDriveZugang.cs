namespace OwnLedger.Storage.OneDrive;

/// <summary>
/// Kennung, unter der OwnLedger bei Microsoft registriert ist. Sie ist kein Geheimnis, ein Kennwort gibt es für Apps auf Geräten nicht.
/// Leer heißt: noch nicht registriert, dann bietet die App OneDrive nicht an. Anleitung in docs/OneDrive.md.
/// </summary>
public sealed record OneDriveZugang(string ClientId, Func<HttpMessageHandler>? Netz = null)
{
    public const string Registriert = "";
}
