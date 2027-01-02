using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;

namespace OwnLedger.Presentation.Grundlage;

/// <summary>
/// Baut nach der Rückkehr aus dem Hintergrund alles im Grafikspeicher neu auf und zeichnet das ganze Fenster.
/// Auf manchen Android-Geräten (gesehen: Pixel 11 Pro) gehen dort Buchstaben verloren, ohne dass Skia es merkt, und Texte bleiben leer.
/// Liegt als unterste Ebene über dem ganzen Fenster, damit alles darüber mitgezeichnet wird.
/// </summary>
public sealed class Bildauffrischung : Control
{
    /// <summary>Das erste Bild kann in die Zeit fallen, in der die Zeichenfläche erst entsteht. Deshalb folgt ein zweites.</summary>
    private static readonly TimeSpan Nachlauf = TimeSpan.FromMilliseconds(700);

    private IActivatableLifetime? _lebenslauf;

    /// <summary>Wird auf dem Zeichenfaden gemeldet, mit der Angabe, ob es einen Grafikspeicher zu leeren gab.</summary>
    internal event Action<bool>? Aufgefrischt;

    public Bildauffrischung() => IsHitTestVisible = false;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _lebenslauf = Avalonia.Application.Current?.TryGetFeature<IActivatableLifetime>();
        if (_lebenslauf is not null) _lebenslauf.Activated += Zurueckgekehrt;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_lebenslauf is not null) _lebenslauf.Activated -= Zurueckgekehrt;
        _lebenslauf = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void Zurueckgekehrt(object? s, ActivatedEventArgs e)
    {
        if (e.Kind != ActivationKind.Background) return;
        InvalidateVisual();
        DispatcherTimer.RunOnce(InvalidateVisual, Nachlauf);
    }

    public override void Render(DrawingContext context) => context.Custom(new Leeren(new Rect(Bounds.Size), frei => Aufgefrischt?.Invoke(frei)));

    private sealed class Leeren(Rect flaeche, Action<bool> fertig) : ICustomDrawOperation
    {
        private bool _erledigt;

        public Rect Bounds => flaeche;
        public bool HitTest(Point p) => false;
        public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);
        public void Dispose() { }

        public void Render(ImmediateDrawingContext context)
        {
            if (_erledigt) return;
            _erledigt = true;
            using var zugriff = context.TryGetFeature<ISkiaSharpApiLeaseFeature>()?.Lease();
            var speicher = zugriff?.GrContext;
            speicher?.Flush();
            speicher?.PurgeResources();
            fertig(speicher is not null);
        }
    }
}
