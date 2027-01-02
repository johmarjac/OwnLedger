using OwnLedger.Application.Tresor;

namespace OwnLedger.Storage.Cloud;

/// <summary>Nur lesbarer Strom, der alles an eine Quelle weitergibt.</summary>
internal abstract class Lesestrom(Stream quelle) : Stream
{
    protected Stream Quelle { get; } = quelle;
    public override bool CanRead => true;
    public override bool CanSeek => Quelle.CanSeek;
    public override bool CanWrite => false;
    public override long Length => Quelle.Length;
    public override long Position { get => Quelle.Position; set => Quelle.Position = value; }
    public override int Read(byte[] puffer, int start, int anzahl) => Quelle.Read(puffer, start, anzahl);
    public override Task<int> ReadAsync(byte[] puffer, int start, int anzahl, CancellationToken abbruch) => ReadAsync(puffer.AsMemory(start, anzahl), abbruch).AsTask();
    public override long Seek(long versatz, SeekOrigin von) => Position = von switch { SeekOrigin.Begin => versatz, SeekOrigin.Current => Position + versatz, _ => Length + versatz };
    public override void Flush() { }
    public override void SetLength(long laenge) => throw new NotSupportedException();
    public override void Write(byte[] puffer, int start, int anzahl) => throw new NotSupportedException();

    public static long LaengeOder0(Stream strom)
    {
        try { return strom.Length; }
        catch (NotSupportedException) { return 0; }
    }
}

/// <summary>Meldet, wie viel gelesen wurde. Springt jemand zurück, um etwas noch einmal zu senden, geht auch der Stand zurück. Schließt die Quelle nicht.</summary>
internal sealed class Zaehlstrom(Stream quelle, Uebertragung uebertragung) : Lesestrom(quelle)
{
    public override long Position
    {
        get => Quelle.Position;
        set { uebertragung.Weiter(value - Quelle.Position); Quelle.Position = value; }
    }

    public override int Read(byte[] puffer, int start, int anzahl)
    {
        uebertragung.Abbruch.ThrowIfCancellationRequested();
        var n = Quelle.Read(puffer, start, anzahl);
        uebertragung.Weiter(n);
        return n;
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> puffer, CancellationToken abbruch = default)
    {
        uebertragung.Abbruch.ThrowIfCancellationRequested();
        var n = await Quelle.ReadAsync(puffer, abbruch);
        uebertragung.Weiter(n);
        return n;
    }
}

/// <summary>Ein Ausschnitt zum Hochladen. Schließt die Quelle nicht, damit ein Versuch sich wiederholen lässt.</summary>
internal sealed class Teilstrom : Lesestrom
{
    private readonly long _von, _laenge;

    public Teilstrom(Stream quelle, long von, long laenge) : base(quelle)
    {
        (_von, _laenge) = (von, laenge);
        if (quelle.Position != von) quelle.Position = von;
    }

    public override long Length => _laenge;
    public override long Position { get => Quelle.Position - _von; set => Quelle.Position = _von + value; }
    public override int Read(byte[] puffer, int start, int anzahl) => Quelle.Read(puffer, start, (int)Math.Min(anzahl, _laenge - Position));
    public override ValueTask<int> ReadAsync(Memory<byte> puffer, CancellationToken abbruch = default) => Quelle.ReadAsync(puffer[..(int)Math.Min(puffer.Length, _laenge - Position)], abbruch);
}

/// <param name="schliessen">Erfährt, ob der Strom bis zum Ende gelesen wurde.</param>
/// <summary>Gibt beim Schließen die Verbindung frei und bricht ab, wenn lange nichts mehr kommt. Sonst bliebe das Synchronisieren nach einem Funkloch hängen.</summary>
internal sealed class Datenstrom(Stream quelle, string anbieter, long? laenge, Action<bool> schliessen) : Lesestrom(quelle)
{
    private static readonly TimeSpan Geduld = TimeSpan.FromSeconds(60);
    private bool _ganz, _zu;

    public override bool CanSeek => false;
    public override long Length => laenge ?? throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override async ValueTask<int> ReadAsync(Memory<byte> puffer, CancellationToken abbruch = default)
    {
        using var frist = CancellationTokenSource.CreateLinkedTokenSource(abbruch);
        frist.CancelAfter(Geduld);
        try
        {
            var n = await Quelle.ReadAsync(puffer, frist.Token);
            _ganz |= n == 0 && puffer.Length > 0;
            return n;
        }
        catch (OperationCanceledException e) when (!abbruch.IsCancellationRequested) { throw new IOException(anbieter + " antwortet nicht mehr.", e); }
        catch (Exception e) when (e is not (IOException or OperationCanceledException)) { throw new IOException($"Die Verbindung zu {anbieter} ist abgebrochen.", e); }
    }

    protected override void Dispose(bool verwaltet)
    {
        if (verwaltet && !_zu) { _zu = true; schliessen(_ganz); }
        base.Dispose(verwaltet);
    }
}
