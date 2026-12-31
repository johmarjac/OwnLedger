using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.VisualTree;

namespace Buchhaltung.Presentation;

public partial class HauptAnsicht : UserControl
{
    private const double Schmal = 700;
    private bool? _istSchmal;
    private IInputPane? _tastatur;
    private IInsetsManager? _leisten;

    public HauptAnsicht()
    {
        InitializeComponent();
        TopLevel.SetAutoSafeAreaPadding(this, false);
    }

    private TopLevel Fenster => TopLevel.GetTopLevel(this)!;

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        var schmal = e.NewSize.Width < Schmal;
        if (schmal == _istSchmal) return;
        _istSchmal = schmal;
        Classes.Set("schmal", schmal);
        Reiter.ItemsPanel = new FuncTemplate<Panel?>(() => schmal ? new UniformGrid { Rows = 1 } : new StackPanel { Margin = new Thickness(8, 12) });
        Reiter.TabStripPlacement = schmal ? Dock.Bottom : Dock.Left;
    }

    // Ränder für Statusleiste, Kamera-Aussparung, Gestenleiste und Bildschirmtastatur.
    // Beides wird hier gemeinsam gesetzt, weil ein eigenes Padding die Automatik von Avalonia aufhebt.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _tastatur = Fenster.InputPane;
        _leisten = Fenster.InsetsManager;
        if (_tastatur is not null) _tastatur.StateChanged += TastaturGeaendert;
        if (_leisten is not null) _leisten.SafeAreaChanged += LeistenGeaendert;
        RaenderSetzen(null);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_tastatur is not null) _tastatur.StateChanged -= TastaturGeaendert;
        if (_leisten is not null) _leisten.SafeAreaChanged -= LeistenGeaendert;
        base.OnDetachedFromVisualTree(e);
    }

    private void LeistenGeaendert(object? s, SafeAreaChangedArgs e) =>
        RaenderSetzen(_tastatur?.State == InputPaneState.Open ? _tastatur.OccludedRect : null);

    private void TastaturGeaendert(object? s, InputPaneStateEventArgs e)
    {
        RaenderSetzen(e.NewState == InputPaneState.Open ? e.EndRect : null);
        if (Classes.Contains("tippt"))
            Avalonia.Threading.Dispatcher.UIThread.Post(
                () => (Fenster.FocusManager?.GetFocusedElement() as Control)?.BringIntoView(),
                Avalonia.Threading.DispatcherPriority.Background);
    }

    private void RaenderSetzen(Rect? tastatur)
    {
        var offen = tastatur is { Height: > 0 };
        Classes.Set("tippt", offen);
        Padding = Raender(_leisten?.SafeAreaPadding ?? default, offen ? Fenster.ClientSize.Height - tastatur!.Value.Top : 0);
    }

    /// <summary>Die Tastatur überdeckt die Gestenleiste, deshalb zählt unten der größere Wert.</summary>
    public static Thickness Raender(Thickness leisten, double tastaturhoehe) =>
        new(leisten.Left, leisten.Top, leisten.Right, Math.Max(leisten.Bottom, tastaturhoehe));
}
