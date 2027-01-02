using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;

namespace OwnLedger.Presentation.Tests;

public class HintergrundTests
{
    /// <summary>Wie Avalonia auf Android ohne Zeichenfläche: gemessen wird mit 1×1 Pixel, angeordnet in voller Größe.</summary>
    private sealed class Rahmen : Decorator
    {
        public bool OhneFlaeche { get; set; }

        protected override Size MeasureOverride(Size availableSize)
        {
            Child!.Measure(OhneFlaeche ? new Size(0.38, 0.38) : availableSize);
            return availableSize;
        }
    }

    [AvaloniaFact]
    public void ImHintergrundEntstandeneSeiteZeigtNachDerRueckkehrIhreTexte()
    {
        var wurzel = new WurzelAnsicht();
        var rahmen = new Rahmen { Child = wurzel };
        var fenster = new Window { Width = 411, Height = 918, Content = rahmen };
        fenster.Show();
        fenster.UpdateLayout();

        rahmen.OhneFlaeche = true;
        rahmen.InvalidateMeasure();
        var titel = new TextBlock { Text = "OwnLedger", HorizontalAlignment = HorizontalAlignment.Center };
        ((Panel)wurzel.Content!).Children.OfType<ContentControl>().First().Content =
            new ScrollViewer { Content = new StackPanel { Children = { new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Children = { titel } } } } };
        fenster.UpdateLayout();

        rahmen.OhneFlaeche = false;
        rahmen.InvalidateMeasure();
        fenster.UpdateLayout();

        Assert.True(titel.Bounds.Width > 20, $"Titel ist {titel.Bounds.Width} breit.");
        fenster.Close();
    }
}
