using OwnLedger.Application;
using OwnLedger.Application.Buchen;
using OwnLedger.Application.Tresor;
using OwnLedger.Infrastructure.Bank;
using OwnLedger.Infrastructure.Daten;
using UglyToad.PdfPig;

namespace OwnLedger.Infrastructure.Buchen;

/// <summary>Holt im Hintergrund den Text aus Belegen, damit die Suche ihn findet. Alles geschieht auf dem Gerät.</summary>
public sealed class Belegtexte(Datenbank datenbank, IBelege belege, IGeraet geraet) : IBelegtexte
{
    private const int HoechstensSeiten = 30, HoechstensGescannt = 5, HoechstensZeichen = 200_000;

    private readonly Lock _sperre = new();
    private readonly HashSet<Guid> _ausgelassen = [];
    private Task _laeuft = Task.CompletedTask;
    private TaskCompletionSource _fortschritt = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _horcht, _nochmal;

    public Task Erschliessen()
    {
        lock (_sperre)
        {
            if (!_horcht) datenbank.Geaendert += (_, _) => Erschliessen();
            _horcht = true;
            _nochmal = true;
            return _laeuft = _laeuft.IsCompleted ? Task.Run(Alle) : _laeuft;
        }
    }

    public string Text(Guid beleg) => datenbank.Lesen(a => a.Liste("SELECT text FROM beleg_text WHERE beleg_id=$id", r => r.GetString(0), ("$id", beleg))).FirstOrDefault() ?? "";

    public async Task<string> Zeilen(Beleg beleg)
    {
        if (beleg.IstXml) return "";
        try
        {
            // Früher gespeicherte Texte haben je Seite nur eine Zeile. Aus dem PDF selbst geht es genauer und schnell.
            if (beleg.IstPdf && await Task.Run(() => PdfText(belege.Inhalt(beleg))) is { Length: > 0 } text) return text;
        }
        catch (Exception) when (datenbank.IstOffen) { }
        catch (Exception) { return ""; }
        try { if (Text(beleg.Id).Length == 0 && !belege.Vorhanden(beleg)) await Task.Run(() => belege.Inhalt(beleg)); }
        catch (Exception) { return ""; }
        var laeuft = Erschliessen();
        while (true)
        {
            // Erst den Stand merken, dann nachsehen, sonst ginge ein gerade fertig gewordener Text verloren.
            Task weiter;
            lock (_sperre) weiter = _fortschritt.Task;
            var fertig = laeuft.IsCompleted;
            try { if (Text(beleg.Id) is { Length: > 0 } gelesen) return gelesen; }
            catch (Exception) when (!datenbank.IstOffen) { return ""; }
            lock (_sperre) if (_ausgelassen.Contains(beleg.Id)) return "";
            if (fertig) return "";
            await Task.WhenAny(weiter, laeuft);
        }
    }

    private async Task Alle()
    {
        try
        {
            while (true)
            {
                lock (_sperre) _nochmal = false;
                if (Offene() is not [var beleg, ..])
                {
                    // Ein Beleg kann genau jetzt dazugekommen sein.
                    lock (_sperre) if (!_nochmal) { _laeuft = Task.CompletedTask; return; }
                    continue;
                }
                string? text = null;
                // Beschädigte Dateien und Eigenheiten fremder PDF-Programme dürfen die übrigen Belege nicht aufhalten.
                try { text = await Lesen(beleg); }
                catch (Exception) when (datenbank.IstOffen) { }
                if (text is null) lock (_sperre) _ausgelassen.Add(beleg.Id);
                else datenbank.Schreiben(a => a.Ausfuehren("INSERT OR REPLACE INTO beleg_text SELECT id, $t FROM beleg WHERE id=$id", ("$id", beleg.Id), ("$t", text.Length > HoechstensZeichen ? text[..HoechstensZeichen] : text)), nebenbei: true);
                lock (_sperre)
                {
                    _fortschritt.SetResult();
                    _fortschritt = new(TaskCreationOptions.RunContinuationsAsynchronously);
                }
            }
        }
        // Der Tresor wurde währenddessen gesperrt. Beim nächsten Öffnen geht es weiter.
        catch (Exception) when (!datenbank.IstOffen) { }
    }

    private List<Beleg> Offene()
    {
        var fertig = datenbank.Lesen(a => a.Liste("SELECT beleg_id FROM beleg_text", r => Guid.Parse(r.GetString(0)))).ToHashSet();
        lock (_sperre) return [.. belege.Suchen().Where(b => !b.IstXml && !fertig.Contains(b.Id) && !_ausgelassen.Contains(b.Id))
            // Nur für die Suche wird nichts geladen. Das Gerät, das den Beleg aufgenommen hat, liest ihn selbst.
            .Where(belege.Vorhanden)];
    }

    /// <summary>Null, wenn dieses Gerät den Text nicht lesen kann. Ein anderes kann es dann noch versuchen.</summary>
    private async Task<string?> Lesen(Beleg beleg)
    {
        if (beleg.IstBild) return geraet.ErkenntText ? await geraet.TextErkennen(belege.Inhalt(beleg)) : null;
        var inhalt = belege.Inhalt(beleg);
        var text = "";
        try { text = PdfText(inhalt); }
        // Was PdfPig nicht versteht, kann das System oft trotzdem darstellen.
        catch (Exception) { }
        if (text.Length > 0) return text;
        if (!geraet.ErkenntText || await geraet.PdfAnzeigen(inhalt, HoechstensGescannt) is not { } seiten) return null;
        var gelesen = new List<string>();
        foreach (var seite in seiten) gelesen.Add(await geraet.TextErkennen(seite) ?? "");
        return string.Join('\n', gelesen).Trim();
    }

    internal static string PdfText(byte[] pdf)
    {
        using var dokument = PdfDocument.Open(pdf);
        return string.Join('\n', dokument.GetPages().Take(HoechstensSeiten).Select(s => string.Join('\n', AuszugPdf.Zeilen(s).Select(z => z.Text)))).Trim();
    }
}
