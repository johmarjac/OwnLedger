using System.Diagnostics;
using OwnLedger.Application;

namespace OwnLedger.Application.Tests;

public sealed class FehlerprotokollTests : IDisposable
{
    private readonly string _ordner = Directory.CreateTempSubdirectory("ownledger").FullName;

    public void Dispose() => Directory.Delete(_ordner, true);

    [Fact]
    public void EnthaeltFehlerartAberKeineInhalte()
    {
        var protokoll = new Fehlerprotokoll(new(_ordner), TimeProvider.System);
        Trace.Listeners.Add(protokoll);
        try
        {
            Trace.WriteLine("Fremde Ausgabe mit Müller GmbH");
            Trace.TraceError("Noch eine mit Müller GmbH");
            try { throw new InvalidOperationException("Rechnung an Müller GmbH", new System.Net.Sockets.SocketException(111)); }
            catch (InvalidOperationException e) { Fehlerprotokoll.Fehler("Test", e); }
        }
        finally { Trace.Listeners.Remove(protokoll); }
        var bericht = protokoll.Bericht("OwnLedger 1");
        Assert.Contains("System.InvalidOperationException", bericht);
        Assert.Contains("System.Net.Sockets.SocketException", bericht);
        Assert.Contains(nameof(EnthaeltFehlerartAberKeineInhalte), bericht);
        Assert.DoesNotContain("Müller", bericht);
        Assert.DoesNotContain(".cs:", bericht);

        for (var i = 0; i < 3000; i++) protokoll.WriteLine(new string('x', 200), "OwnLedger");
        Assert.InRange(new FileInfo(Path.Combine(_ordner, "fehlerprotokoll.txt")).Length, 50_000, 250_000);
        protokoll.Leeren();
        Assert.Empty(protokoll.Lesen());
    }
}
