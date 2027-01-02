using System.Text;
using OwnLedger.Application;
using OwnLedger.Application.Tresor;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace OwnLedger.Storage.Cloud;

public sealed class SftpKonto(IGeraet geraet, Datenordner ordner, TimeProvider uhr) : Serverkonto("sftp", "SFTP", 22, geraet, ordner, uhr)
{
    public override string Hinweis => "Für einen Server mit SSH-Zugang oder eine Storage Box. Beim ersten Mal bestätigst du den Fingerabdruck des Servers.";
    public override IReadOnlyList<Anmeldefeld> Felder { get; } =
    [
        new("server", "Server", "files.example.de"), new("port", "Port", "22"), new("benutzer", "Benutzername"), new("passwort", "Passwort", Geheim: true, Pflicht: false),
        new("schluessel", "oder privater Schlüssel", "-----BEGIN OPENSSH PRIVATE KEY-----", Pflicht: false, Mehrzeilig: true), new("ordner", "Ordner auf dem Server", "OwnLedger"),
    ];

    private protected override string Zusatz(IReadOnlyDictionary<string, string> eingaben) => eingaben.GetValueOrDefault("schluessel")?.Trim() ?? "";

    internal override async Task<IServerzugang> Verbinden(Serverdaten daten, CancellationToken abbruch)
    {
        var verfahren = new List<AuthenticationMethod>();
        if (daten.Zusatz.Length > 0)
        {
            try { verfahren.Add(new PrivateKeyAuthenticationMethod(daten.Benutzer, new PrivateKeyFile(new MemoryStream(Encoding.ASCII.GetBytes(daten.Zusatz + "\n")), daten.Passwort.Length > 0 ? daten.Passwort : null))); }
            catch (Exception e) when (e is SshException or InvalidOperationException or FormatException) { throw new FachlicherFehler("Der private Schlüssel ist nicht lesbar. Ist er geschützt, gib sein Kennwort im Feld „Passwort“ ein.", e); }
        }
        else if (daten.Passwort.Length == 0) throw new FachlicherFehler("Bitte gib ein Passwort oder einen privaten Schlüssel ein.");
        else
        {
            verfahren.Add(new PasswordAuthenticationMethod(daten.Benutzer, daten.Passwort));
            var abfrage = new KeyboardInteractiveAuthenticationMethod(daten.Benutzer);
            // Manche Server fragen das Passwort nur auf diesem Weg ab.
            abfrage.AuthenticationPrompt += (_, e) => { foreach (var frage in e.Prompts.Where(f => !f.IsEchoed)) frage.Response = daten.Passwort; };
            verfahren.Add(abfrage);
        }
        var client = new SftpClient(new ConnectionInfo(daten.Server, daten.Port, daten.Benutzer, [.. verfahren]) { Timeout = TimeSpan.FromSeconds(20) }) { OperationTimeout = TimeSpan.FromMinutes(2), KeepAliveInterval = TimeSpan.FromSeconds(30) };
        string? fremd = null;
        client.HostKeyReceived += (_, e) =>
        {
            var finger = "SHA256:" + e.FingerPrintSHA256;
            e.CanTrust = finger == daten.Fingerabdruck;
            if (!e.CanTrust) fremd = finger;
        };
        try { await client.ConnectAsync(abbruch); }
        catch (Exception e)
        {
            client.Dispose();
            if (fremd is not null) throw daten.Fingerabdruck.Length == 0 ? new ServerUnbekanntException(fremd) : AndererServer();
            if (e is SshAuthenticationException) throw new ServerdatenFalschException(e);
            throw;
        }
        return new Zugang(client);
    }

    private sealed class Zugang(SftpClient client) : IServerzugang
    {
        public async Task Wachhalten(CancellationToken abbruch) => await client.GetAttributesAsync(".", abbruch);

        public async Task<List<(string Name, bool IstOrdner, long Groesse)>> Kinder(string pfad, CancellationToken abbruch)
        {
            var kinder = new List<(string, bool, long)>();
            try
            {
                await foreach (var d in client.ListDirectoryAsync(pfad, abbruch))
                    if (d.Name is not ("." or "..")) kinder.Add((d.Name, d.IsDirectory, d.Length));
            }
            catch (SftpPathNotFoundException) { }
            return kinder;
        }

        public async Task<(Stream, long?)?> Lesen(string pfad, CancellationToken abbruch)
        {
            try
            {
                var laenge = (await client.GetAttributesAsync(pfad, abbruch)).Size;
                return (await client.OpenAsync(pfad, FileMode.Open, FileAccess.Read, abbruch), laenge);
            }
            catch (SftpPathNotFoundException) { return null; }
        }

        public async Task<bool> Schreiben(string pfad, Stream inhalt, CancellationToken abbruch)
        {
            try
            {
                await client.UploadFileAsync(inhalt, pfad, true, null, abbruch);
                return true;
            }
            catch (SftpPathNotFoundException) { return false; }
            catch (SftpPermissionDeniedException e) { throw new FachlicherFehler("Der Server verweigert das Schreiben in diesen Ordner.", e); }
        }

        public async Task Umbenennen(string pfad, string ziel)
        {
            // Nur die Erweiterung von OpenSSH ersetzt das Ziel in einem Schritt.
            try { client.RenameFile(pfad, ziel, isPosix: true); }
            catch (NotSupportedException)
            {
                await Loeschen(ziel);
                await client.RenameFileAsync(pfad, ziel, default);
            }
        }

        public async Task Loeschen(string pfad)
        {
            try { await client.DeleteFileAsync(pfad, default); }
            catch (SftpPathNotFoundException) { }
        }

        public async Task OrdnerAnlegen(string pfad)
        {
            for (var ende = pfad.IndexOf('/', 1); ; ende = pfad.IndexOf('/', ende + 1))
            {
                var teil = ende < 0 ? pfad : pfad[..ende];
                if (!await client.ExistsAsync(teil, default))
                {
                    try { await client.CreateDirectoryAsync(teil, default); }
                    catch (SftpPermissionDeniedException e) { throw new FachlicherFehler("Der Server erlaubt nicht, den Ordner anzulegen.", e); }
                    catch (SshException) when (client.Exists(teil)) { } // Ein anderes Gerät war schneller.
                }
                if (ende < 0) return;
            }
        }

        public void Dispose()
        {
            try { client.Dispose(); }
            catch (Exception e) when (e is SshException or ObjectDisposedException or IOException) { }
        }
    }
}
