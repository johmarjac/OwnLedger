using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using OwnLedger.Presentation.Grundlage;

namespace OwnLedger.Presentation.Tests;

public class BildauffrischungTests
{
    /// <summary>Ob Buchstaben auf dem Gerät wirklich wiederkommen, zeigt nur ein echter Grafikchip. Hier zählt, dass das ganze Fenster neu gezeichnet wird.</summary>
    [AvaloniaFact]
    public void LiegtUnterAllemUndErfasstDasGanzeFenster()
    {
        var wurzel = new WurzelAnsicht();
        var fenster = new Window { Width = 400, Height = 800, Content = wurzel };
        var auffrischung = (Bildauffrischung)((Panel)wurzel.Content!).Children[0];
        var anzahl = 0;
        auffrischung.Aufgefrischt += _ => Interlocked.Increment(ref anzahl);
        fenster.Show();
        fenster.CaptureRenderedFrame();
        Assert.Equal(1, anzahl);
        Assert.Equal(fenster.ClientSize, auffrischung.Bounds.Size);

        auffrischung.InvalidateVisual();
        fenster.CaptureRenderedFrame();
        Assert.Equal(2, anzahl);
        fenster.Close();
    }
}
