using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using OwnLedger.Application.Tresor;
using OwnLedger.Storage.Cloud;

namespace OwnLedger.Storage.OneDrive;

/// <summary>Ein Tresorordner im App-Ordner des Benutzers.</summary>
public sealed class OneDriveOrdner(OneDriveKonto konto, string ordner) : ISpeicherort
{
    /// <summary>Microsoft verlangt Vielfache von 320 KiB. Bis zu dieser Größe reicht ein einzelner Aufruf.</summary>
    internal const int Stueck = 16 * 320 * 1024;

    public string Name => "OneDrive, " + ordner;
    public int Gleichzeitig => 4;

    public async Task<bool> Erreichbar(CancellationToken abbruch = default)
    {
        try
        {
            using var antwort = await konto.Senden(HttpMethod.Get, OneDriveKonto.Hauptadresse, null, abbruch);
            OneDriveKonto.Pruefen(antwort);
            return true;
        }
        catch (IOException) { return false; }
    }

    public async Task<IReadOnlyDictionary<string, long>> Groessen(string unterordner, CancellationToken abbruch = default) =>
        (await konto.Kinder(Adresse(unterordner), abbruch)).Where(k => !k.IstOrdner).DistinctBy(k => k.Name).ToDictionary(k => k.Name, k => k.Groesse);

    public async Task<Stream?> Lesen(string pfad, CancellationToken abbruch = default)
    {
        var antwort = await konto.Senden(HttpMethod.Get, Adresse(pfad) + "/content", null, abbruch);
        if (antwort.StatusCode is HttpStatusCode.Found or HttpStatusCode.Redirect or HttpStatusCode.TemporaryRedirect && antwort.Headers.Location is { } ziel)
        {
            antwort.Dispose();
            if (ziel.Scheme != Uri.UriSchemeHttps) throw new IOException("OneDrive hat unerwartet geantwortet.");
            // Ohne Anmeldung: Das Token darf nie an einen anderen Server gehen.
            antwort = await konto.Netz.Senden(() => new(HttpMethod.Get, ziel), abbruch);
        }
        try
        {
            if (antwort.StatusCode == HttpStatusCode.NotFound)
            {
                antwort.Dispose();
                return null;
            }
            OneDriveKonto.Pruefen(antwort);
            return await konto.Netz.Strom(antwort);
        }
        catch
        {
            antwort.Dispose();
            throw;
        }
    }

    public async Task Schreiben(string pfad, Stream inhalt, CancellationToken abbruch = default)
    {
        if (inhalt.Length <= Stueck)
        {
            using var antwort = await MitOrdner(pfad, () => konto.Senden(HttpMethod.Put, Adresse(pfad) + "/content", () => Netz.Hochladen(inhalt, 0, inhalt.Length), abbruch));
            OneDriveKonto.Pruefen(antwort);
            return;
        }

        using var beginn = await MitOrdner(pfad, () => konto.Senden(HttpMethod.Post, Adresse(pfad) + "/createUploadSession", () => Browserkonto.JsonText("""{"item":{"@microsoft.graph.conflictBehavior":"replace"}}"""), abbruch));
        OneDriveKonto.Pruefen(beginn);
        using var sitzung = await konto.Json(beginn, abbruch);
        if (Browserkonto.Feld(sitzung, "uploadUrl") is not { } ziel || !ziel.StartsWith("https://", StringComparison.Ordinal)) throw new IOException("OneDrive hat unerwartet geantwortet.");
        for (long start = 0; start < inhalt.Length; start += Stueck)
        {
            var (von, menge) = (start, Math.Min(Stueck, inhalt.Length - start));
            using var antwort = await konto.Netz.Senden(() =>
            {
                var stueck = Netz.Hochladen(inhalt, von, menge);
                stueck.Headers.ContentRange = new ContentRangeHeaderValue(von, von + menge - 1, inhalt.Length);
                return new(HttpMethod.Put, ziel) { Content = stueck };
            }, abbruch);
            OneDriveKonto.Pruefen(antwort);
        }
    }

    public async Task Umbenennen(string pfad, string neuerName)
    {
        if (await Versuch() == HttpStatusCode.Conflict)
        {
            // Falls OneDrive das Ziel nicht selbst ersetzt. Der Abgleich kommt mit der kurzen Lücke zurecht.
            await Loeschen(pfad.Contains('/') ? pfad[..(pfad.IndexOf('/') + 1)] + neuerName : neuerName);
            if (await Versuch() == HttpStatusCode.Conflict) throw new IOException("Umbenennen hat nicht gewirkt.");
        }

        async Task<HttpStatusCode> Versuch()
        {
            using var antwort = await konto.Senden(HttpMethod.Patch, Adresse(pfad), () => Browserkonto.JsonText($$"""{"name":"{{JsonEncodedText.Encode(neuerName)}}","@microsoft.graph.conflictBehavior":"replace"}"""));
            if (antwort.StatusCode != HttpStatusCode.Conflict) OneDriveKonto.Pruefen(antwort);
            return antwort.StatusCode;
        }
    }

    public async Task Loeschen(string pfad)
    {
        using var antwort = await konto.Senden(HttpMethod.Delete, Adresse(pfad));
        if (antwort.StatusCode != HttpStatusCode.NotFound) OneDriveKonto.Pruefen(antwort);
    }

    /// <summary>Fehlende Ordner legt OneDrive beim Schreiben meist selbst an. Falls nicht, geschieht es hier, und der Aufruf läuft noch einmal.</summary>
    private async Task<HttpResponseMessage> MitOrdner(string pfad, Func<Task<HttpResponseMessage>> aufruf)
    {
        var antwort = await aufruf();
        if (antwort.StatusCode != HttpStatusCode.NotFound) return antwort;
        antwort.Dispose();
        await Anlegen(OneDriveKonto.Hauptadresse, ordner);
        if (pfad.IndexOf('/') is > 0 and var trenner) await Anlegen(Adresse(""), pfad[..trenner]);
        return await aufruf();

        async Task Anlegen(string wo, string name)
        {
            using var a = await konto.Senden(HttpMethod.Post, wo + "/children", () => Browserkonto.JsonText($$"""{"name":"{{JsonEncodedText.Encode(name)}}","folder":{},"@microsoft.graph.conflictBehavior":"fail"}"""));
            if (a.StatusCode != HttpStatusCode.Conflict) OneDriveKonto.Pruefen(a);
        }
    }

    private string Adresse(string pfad) => OneDriveKonto.Adresse(pfad.Length == 0 ? ordner : ordner + "/" + pfad);
}
