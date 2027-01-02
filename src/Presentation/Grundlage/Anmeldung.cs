using OwnLedger.Application;
using OwnLedger.Application.Tresor;

namespace OwnLedger.Presentation.Grundlage;

internal static class Anmeldung
{
    /// <summary>Fragt die nötigen Angaben ab und meldet an. Nach einem Fehler bleibt alles ausgefüllt.</summary>
    /// <exception cref="OperationCanceledException">Der Benutzer hat abgebrochen.</exception>
    public static async Task Zeigen(IDialoge dialoge, ICloudkonto konto)
    {
        var titel = "Anmeldung: " + konto.Name;
        if (konto.Felder.Count == 0)
        {
            await dialoge.WaehrendDessen(titel, konto.Hinweis, u => konto.Anmelden(null, u.Abbruch));
            return;
        }
        var (angaben, fehler) = (konto.Vorgaben, (string?)null);
        while (true)
        {
            if (await dialoge.Ausfuellen(titel, konto.Hinweis, konto.Felder, angaben, "Verbinden", fehler) is not { } eingaben) throw new OperationCanceledException();
            angaben = eingaben;
            try
            {
                try { await Versuchen(eingaben); }
                catch (ServerUnbekanntException e)
                {
                    if (!await dialoge.Bestaetigen("Ist das dein Server?", $"Der Server weist sich mit diesem Fingerabdruck aus:\n\n{e.Fingerabdruck}\n\nVergleiche ihn mit dem, den dein Anbieter nennt oder den der Server selbst anzeigt. OwnLedger verbindet sich danach nur noch, wenn er gleich bleibt.", "Ja, verbinden")) continue;
                    await Versuchen(new Dictionary<string, string>(eingaben) { [ServerUnbekanntException.Feld] = e.Fingerabdruck });
                }
                return;
            }
            catch (FachlicherFehler e) { fehler = e.Message; }
        }

        Task Versuchen(IReadOnlyDictionary<string, string> eingaben) =>
            dialoge.WaehrendDessen(titel, konto.Schluessel == "nextcloud" ? "Melde dich im Browser an, der sich gerade öffnet, und erlaube den Zugriff. Kehre danach hierher zurück." : "Die Verbindung wird geprüft …", u => konto.Anmelden(eingaben, u.Abbruch));
    }

    /// <summary>Lässt einen Anbieter wählen. Null bei Abbruch, Nummer hinter dem letzten für die zusätzliche Antwort.</summary>
    public static async Task<int?> Waehlen(IDialoge dialoge, string titel, string text, IReadOnlyList<ICloudkonto> konten, params string[] weitere) =>
        await dialoge.Waehlen(titel, text, [.. konten.Select(k => k.Name), .. weitere]);

    /// <summary>Der Speicherort in einem Satz, hinter „mit“, „aus“ und „in“ und am Satzanfang.</summary>
    public static (string Mit, string Wer) Ort(string? cloud) => cloud switch
    {
        "onedrive" => ("OneDrive", "OneDrive"),
        "google" => ("Google Drive", "Google Drive"),
        "nextcloud" => ("deiner Nextcloud", "Deine Nextcloud"),
        "s3" => ("deinem S3-Speicher", "Dein S3-Speicher"),
        "sftp" => ("deinem SFTP-Server", "Dein SFTP-Server"),
        "ftp" => ("deinem FTP-Server", "Dein FTP-Server"),
        _ => ("deinem Ordner", "Dein Ordner"),
    };
}
