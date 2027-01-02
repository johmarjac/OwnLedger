using System.Net;
using System.Net.Sockets;
using System.Text;

namespace OwnLedger.Storage.Cloud;

/// <summary>Nimmt am PC die Antwort der Anmeldung entgegen: ein kurzlebiger Empfänger, der nur auf diesem Rechner erreichbar ist (RFC 8252).</summary>
public static class Ruecksprung
{
    private const string Seite = "<!doctype html><html lang=\"de\"><meta charset=\"utf-8\"><title>OwnLedger</title><body style=\"font-family:system-ui;margin:15vh auto;max-width:28rem;padding:0 1rem\"><h1>Fertig</h1><p>Du kannst dieses Fenster schließen und zu OwnLedger zurückkehren.</p>";

    public static async Task<Uri> Abwarten(Func<string, Uri> adresse, Action<Uri> browserOeffnen, CancellationToken abbruch)
    {
        // Microsoft und Google erlauben bei localhost jeden Port. Der Browser kann darunter IPv4 oder IPv6 verstehen.
        using var empfaenger = new TcpListener(IPAddress.Loopback, 0);
        empfaenger.Start();
        var port = ((IPEndPoint)empfaenger.LocalEndpoint).Port;
        using var empfaenger6 = MitIpv6(port);

        var ziel = $"http://localhost:{port}";
        browserOeffnen(adresse(ziel));
        using var ende = CancellationTokenSource.CreateLinkedTokenSource(abbruch);
        var annahmen = new List<Task<Socket>> { empfaenger.AcceptSocketAsync(ende.Token).AsTask() };
        if (empfaenger6 is not null) annahmen.Add(empfaenger6.AcceptSocketAsync(ende.Token).AsTask());
        try
        {
            while (true)
            {
                var fertig = await Task.WhenAny(annahmen);
                var stelle = annahmen.IndexOf(fertig);
                using var verbindung = await fertig;
                annahmen[stelle] = (stelle == 0 ? empfaenger : empfaenger6!).AcceptSocketAsync(ende.Token).AsTask();
                if (await Beantworten(verbindung, ziel, abbruch) is { } antwort) return antwort;
            }
        }
        finally
        {
            await ende.CancelAsync();
            foreach (var rest in annahmen) _ = rest.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result.Dispose(); else _ = t.Exception; }, TaskScheduler.Default);
        }
    }

    /// <summary>Null ohne IPv6 oder bei belegtem Port, dann genügt IPv4.</summary>
    private static TcpListener? MitIpv6(int port)
    {
        try
        {
            var empfaenger = new TcpListener(IPAddress.IPv6Loopback, port);
            empfaenger.Start();
            return empfaenger;
        }
        catch (SocketException) { return null; }
    }

    /// <summary>Liefert die aufgerufene Adresse, oder null bei Nebenanfragen wie dem Seitensymbol.</summary>
    private static async Task<Uri?> Beantworten(Socket verbindung, string ziel, CancellationToken abbruch)
    {
        using var frist = CancellationTokenSource.CreateLinkedTokenSource(abbruch);
        // Browser öffnen auch Verbindungen auf Vorrat, auf denen nichts kommt.
        frist.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            await using var strom = new NetworkStream(verbindung);
            var puffer = new byte[16 * 1024];
            var gelesen = 0;
            string text;
            do
            {
                var n = await strom.ReadAsync(puffer.AsMemory(gelesen), frist.Token);
                if (n == 0) return null;
                gelesen += n;
                text = Encoding.ASCII.GetString(puffer, 0, gelesen);
            }
            while (!text.Contains("\r\n\r\n", StringComparison.Ordinal) && gelesen < puffer.Length);
            var teile = text.Split("\r\n", 2)[0].Split(' ');
            var gueltig = teile is ["GET", ['/', '?', ..], ..];
            var seite = Encoding.UTF8.GetBytes(gueltig ? Seite : "");
            await strom.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {(gueltig ? "200 OK" : "404 Not Found")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {seite.Length}\r\nConnection: close\r\n\r\n"), frist.Token);
            await strom.WriteAsync(seite, frist.Token);
            return gueltig ? new Uri(ziel + teile[1]) : null;
        }
        catch (IOException) { return null; }
        catch (OperationCanceledException) when (!abbruch.IsCancellationRequested) { return null; }
    }
}
