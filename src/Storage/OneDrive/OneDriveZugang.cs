namespace OwnLedger.Storage.OneDrive;

/// <summary>
/// Kennung, unter der OwnLedger bei Microsoft registriert ist. Sie ist kein Geheimnis, ein Kennwort gibt es für Apps auf Geräten nicht.
/// Leer bietet die App OneDrive nicht an. Anleitung in docs/OneDrive.md.
/// </summary>
public sealed record OneDriveZugang(string ClientId, Func<HttpMessageHandler>? Netz = null)
{
    public const string Registriert = "1c72462c-8803-4a7b-88d5-29d792a45995";
}
