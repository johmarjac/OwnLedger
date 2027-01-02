using System.Net;
using OwnLedger.Application;
using OwnLedger.Application.Tresor;
using OwnLedger.Storage.Cloud;

namespace OwnLedger.Storage.OneDrive;

/// <summary>OneDrive über Microsoft Graph. OwnLedger sieht dort nur seinen eigenen Ordner „Apps/OwnLedger“.</summary>
public sealed class OneDriveKonto(OneDriveZugang zugang, IGeraet geraet, Datenordner ordner, TimeProvider uhr) : Browserkonto("onedrive", "OneDrive", "Microsoft", zugang.Netz, geraet, ordner, uhr)
{
    private const string Microsoft = "https://login.microsoftonline.com/common/oauth2/v2.0/";
    private const string Wurzel = "https://graph.microsoft.com/v1.0/me/drive/special/approot";
    private const string Rechte = "Files.ReadWrite.AppFolder offline_access";

    public override string Hinweis => "Melde dich im Browser an, der sich gerade öffnet. OwnLedger bekommt nur Zugriff auf einen eigenen Ordner in deinem OneDrive und erfährt dein Passwort nicht.";
    protected override string ClientId => zugang.ClientId;
    protected override string Anmeldestelle => Microsoft + "authorize";
    protected override string Tokenstelle => Microsoft + "token";
    protected override (string, string)[] Anmeldeangaben => [("response_mode", "query"), ("scope", Rechte), ("prompt", "select_account")];
    protected override (string, string)[] Tokenangaben => [("scope", Rechte)];

    protected override async Task<IEnumerable<string>> Tresorordner() => (await Kinder(Wurzel)).Where(k => k.IstOrdner).Select(k => k.Name);

    internal override ISpeicherort Ort(string tresorordner) => new OneDriveOrdner(this, tresorordner);

    /// <summary>Adresse zu einem Pfad im App-Ordner.</summary>
    internal static string Adresse(string pfad) => Wurzel + ":/" + Maskiert(pfad) + ":";

    internal async Task<List<(string Name, bool IstOrdner, long Groesse)>> Kinder(string adresse, CancellationToken abbruch = default)
    {
        var kinder = new List<(string, bool, long)>();
        string? seite = adresse + "/children?$select=name,folder,size&$top=200";
        while (seite is not null)
        {
            using var antwort = await Senden(HttpMethod.Get, seite, null, abbruch);
            if (antwort.StatusCode == HttpStatusCode.NotFound) return [];
            Pruefen(antwort);
            using var inhalt = await Json(antwort, abbruch) ?? throw new IOException("OneDrive hat unerwartet geantwortet.");
            foreach (var kind in inhalt.RootElement.GetProperty("value").EnumerateArray()) kinder.Add((kind.GetProperty("name").GetString()!, kind.TryGetProperty("folder", out _), kind.TryGetProperty("size", out var groesse) && groesse.TryGetInt64(out var bytes) ? bytes : -1));
            seite = Feld(inhalt, "@odata.nextLink");
            if (seite is not null && !seite.StartsWith("https://graph.microsoft.com/", StringComparison.Ordinal)) throw new IOException("OneDrive hat unerwartet geantwortet.");
        }
        return kinder;
    }

    internal static string Hauptadresse => Wurzel;

    internal static void Pruefen(HttpResponseMessage antwort)
    {
        if (antwort.IsSuccessStatusCode) return;
        throw antwort.StatusCode switch
        {
            HttpStatusCode.InsufficientStorage => new FachlicherFehler("Dein OneDrive ist voll. Auf diesem Gerät ist alles gespeichert."),
            HttpStatusCode.Forbidden => new FachlicherFehler("OneDrive verweigert den Zugriff. Bei einem Firmenkonto muss ihn eventuell die Verwaltung freigeben."),
            var code => new IOException($"OneDrive meldet einen Fehler ({(int)code})."),
        };
    }
}
