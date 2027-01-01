using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using OwnLedger.Application.Buchen;
using OwnLedger.Domain.Buchen;
using OwnLedger.Presentation.Buchen;
using OwnLedger.Presentation.Grundlage;
using OwnLedger.Presentation.Navigation;
using OwnLedger.Presentation.Stammdaten;

namespace OwnLedger.Presentation.Tests;

public partial class OberflaecheTests
{
    /// <summary>Alles, was die Vorlesefunktion des Geräts zu hören bekommt.</summary>
    private static List<string> Vorgelesen(Window fenster)
    {
        Dispatcher.UIThread.RunJobs();
        Zeichnen(fenster);
        return [.. fenster.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible).Select(ControlAutomationPeer.CreatePeerForElement)
            .SelectMany(p => new[] { p.GetName(), p.GetProvider<IValueProvider>()?.Value }).OfType<string>().Where(t => t.Length > 0)];
    }

    private static void NurLesbares(Window fenster, string wo)
    {
        var intern = Vorgelesen(fenster).Where(t => t.Contains("OwnLedger.") || t.Contains("Avalonia.") || t.Contains(" { ") || t.Contains("System.")).Distinct().ToList();
        Assert.True(intern.Count == 0, $"{wo}: {string.Join(" | ", intern)}");
    }

    /// <summary>Ohne eigenen Text liest Avalonia den Namen der Klasse oder alle Felder des Datensatzes vor.</summary>
    [AvaloniaTheory]
    [InlineData(390)]
    [InlineData(1200)]
    public async Task VorgelesenWerdenKeineInternenNamen(int breite)
    {
        using var dienste = await MitKunde(new TestFenster());
        NeueRechnung(dienste, 100);
        var (wurzel, haupt) = (dienste.GetRequiredService<WurzelModell>(), dienste.GetRequiredService<HauptModell>());
        var buchen = dienste.GetRequiredService<Buchungsdienste>();
        var kategorie = buchen.Stammdaten.Kategorien().First(k => k.Richtung == Domain.Stammdaten.Buchungsrichtung.Ausgabe);
        buchen.Buchungen.Speichern(new Buchung(0, Buchungsart.Ausgabe, buchen.Heute, "Serverkosten", [new(kategorie.Id, null, new(2380), Domain.Steuern.Steuerfall.Steuerpflichtig, 19, new(380))], buchen.Stammdaten.Geldkonten()[0].Id));
        var fenster = Zeigen(dienste, breite, 4000, out _);
        foreach (var seite in haupt.Seiten)
        {
            haupt.Aktuell = seite;
            NurLesbares(fenster, seite.Titel);
            Assert.Contains(Programmversion.Kurz, Vorgelesen(fenster));
        }
        Assert.Contains("Bank", Vorgelesen(fenster));
        if (breite < WurzelAnsicht.SchmalUnter)
        {
            haupt.Aktuell = haupt.Leiste[^1];
            NurLesbares(fenster, "Mehr");
        }

        Seite<BuchungenSeite>(dienste);
        Assert.Contains(Vorgelesen(fenster), t => t.StartsWith("Serverkosten, ", StringComparison.Ordinal) && t.Contains("\u221223,80 €"));
        Seite<KontakteSeite>(dienste);
        Assert.Contains(Vorgelesen(fenster), t => t.StartsWith("Kunde GmbH, Kunde", StringComparison.Ordinal));

        await wurzel.Sperren();
        NurLesbares(fenster, "Sperrseite");
        Assert.Contains("Testfirma", Vorgelesen(fenster));
        Assert.Contains(Programmversion.Kurz, Vorgelesen(fenster));
        fenster.Close();
    }
}
