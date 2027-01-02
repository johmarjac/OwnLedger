using System.Net.Security;
using System.Security.Cryptography;
using System.Text;
using FluentFTP;
using FluentFTP.Exceptions;
using OwnLedger.Application;
using OwnLedger.Application.Tresor;

namespace OwnLedger.Storage.Cloud;

public sealed class FtpKonto(IGeraet geraet, Datenordner ordner, TimeProvider uhr) : Serverkonto("ftp", "FTP", 21, geraet, ordner, uhr)
{
    private const string Offen = "offen";

    public override string Hinweis => "Die Verbindung ist mit TLS verschlüsselt (FTPS). Kann dein Server das nicht, liest jeder im Netz dein Passwort mit. Die Dateien selbst sind immer verschlüsselt. Bietet dein Server SFTP an, nimm besser das.";
    public override IReadOnlyList<Anmeldefeld> Felder { get; } =
    [
        new("server", "Server", "ftp.example.de"), new("port", "Port", "21"), new("benutzer", "Benutzername"), new("passwort", "Passwort", Geheim: true), new("ordner", "Ordner auf dem Server", "OwnLedger"),
        new(Offen, "Unverschlüsselte Verbindung erlauben (unsicher)", Pflicht: false, Schalter: true),
    ];

    private protected override string Zusatz(IReadOnlyDictionary<string, string> eingaben) => eingaben.GetValueOrDefault(Offen) == "ja" ? Offen : "";

    internal override async Task<IServerzugang> Verbinden(Serverdaten daten, CancellationToken abbruch)
    {
        var client = new AsyncFtpClient(daten.Server, daten.Benutzer, daten.Passwort, daten.Port) { Encoding = Encoding.UTF8 }; // Nicht jeder Server meldet, dass er UTF-8 kann. Umlaute gingen sonst verloren.
        client.Config.EncryptionMode = daten.Zusatz == Offen ? FtpEncryptionMode.None : daten.Port == 990 ? FtpEncryptionMode.Implicit : FtpEncryptionMode.Explicit;
        client.Config.ConnectTimeout = client.Config.DataConnectionConnectTimeout = 20_000;
        client.Config.ReadTimeout = client.Config.DataConnectionReadTimeout = 60_000;
        string? fremd = null;
        client.ValidateCertificate += (_, e) =>
        {
            var finger = "SHA256:" + e.Certificate.GetCertHashString(HashAlgorithmName.SHA256);
            e.Accept = e.PolicyErrors == SslPolicyErrors.None || finger == daten.Fingerabdruck;
            if (!e.Accept) fremd = finger;
        };
        try { await client.Connect(abbruch); }
        catch (Exception e)
        {
            client.Dispose();
            if (fremd is not null) throw daten.Fingerabdruck.Length == 0 ? new ServerUnbekanntException(fremd) : AndererServer();
            if (e is FtpSecurityNotAvailableException) throw new FachlicherFehler("Der Server bietet keine verschlüsselte Verbindung an. Du kannst die unverschlüsselte erlauben, dann ist dein Passwort unterwegs aber lesbar.", e);
            if (e is FtpAuthenticationException) throw new ServerdatenFalschException(e);
            throw;
        }
        return new Zugang(client);
    }

    private sealed class Zugang(AsyncFtpClient client) : IServerzugang
    {
        private static bool Fehlt(FtpCommandException e) => e.CompletionCode is "550" or "553" or "450";
        private static FtpCommandException? Befehl(Exception? e) => e is null or FtpCommandException ? e as FtpCommandException : Befehl(e.InnerException);

        /// <summary>Jede Datei braucht einen eigenen Port. Viele Server haben davon wenige und geben sie erst nach einer Minute wieder frei (425).</summary>
        private static async Task<T> Geduldig<T>(Func<Task<T>> arbeit, CancellationToken abbruch)
        {
            for (var versuch = 0; ; versuch++)
            {
                try { return await arbeit(); }
                catch (FtpException e) when (versuch < 15 && Befehl(e)?.CompletionCode == "425") { await Task.Delay(TimeSpan.FromSeconds(5), abbruch); }
            }
        }

        public async Task Wachhalten(CancellationToken abbruch) => await client.GetWorkingDirectory(abbruch);

        public async Task<List<(string Name, bool IstOrdner, long Groesse)>> Kinder(string pfad, CancellationToken abbruch)
        {
            try { return [.. (await Geduldig(() => client.GetListing(pfad, abbruch), abbruch)).Select(d => (d.Name, d.Type == FtpObjectType.Directory, d.Size))]; }
            catch (FtpCommandException e) when (Fehlt(e)) { return []; }
        }

        public async Task<(Stream, long?)?> Lesen(string pfad, CancellationToken abbruch)
        {
            var laenge = await client.GetFileSize(pfad, -1, abbruch);
            try { return (await Geduldig(() => client.OpenRead(pfad, FtpDataType.Binary, 0, laenge, abbruch), abbruch), laenge < 0 ? null : laenge); }
            catch (FtpCommandException e) when (Fehlt(e)) { return null; }
        }

        public async Task<bool> Schreiben(string pfad, Stream inhalt, CancellationToken abbruch)
        {
            try
            {
                return await Geduldig(() =>
                {
                    inhalt.Position = 0;
                    return client.UploadStream(inhalt, pfad, FtpRemoteExists.OverwriteInPlace, false, null, abbruch);
                }, abbruch) == FtpStatus.Success;
            }
            catch (FtpException e) when (Befehl(e) is { } befehl)
            {
                if (befehl.CompletionCode == "552") throw new FachlicherFehler("Auf dem Server ist kein Platz mehr. Auf diesem Gerät ist alles gespeichert.", e);
                if (Fehlt(befehl)) return false;
                throw;
            }
        }

        public async Task Umbenennen(string pfad, string ziel)
        {
            try { await client.Rename(pfad, ziel); }
            catch (FtpCommandException)
            {
                // Nicht jeder Server ersetzt ein vorhandenes Ziel. Der Abgleich kommt mit der kurzen Lücke zurecht.
                await Loeschen(ziel);
                await client.Rename(pfad, ziel);
            }
        }

        public async Task Loeschen(string pfad)
        {
            try { await client.DeleteFile(pfad); }
            catch (FtpCommandException e) when (Fehlt(e)) { }
        }

        public async Task OrdnerAnlegen(string pfad)
        {
            if (!await client.DirectoryExists(pfad)) await client.CreateDirectory(pfad, true);
        }

        public void Dispose()
        {
            try { client.Dispose(); }
            catch (Exception e) when (e is FtpException or IOException or ObjectDisposedException or System.Net.Sockets.SocketException) { }
        }
    }
}
