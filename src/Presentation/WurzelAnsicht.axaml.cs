using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace OwnLedger.Presentation;

public partial class WurzelAnsicht : UserControl
{
    public const double SchmalUnter = 700;
    private const double KleinsteFlaeche = 10;
    private Size? _flaeche;
    private bool? _istSchmal;
    private IInputPane? _tastatur;
    private IInsetsManager? _leisten;
    private TopLevel? _fenster;

    public WurzelAnsicht()
    {
        InitializeComponent();
        TopLevel.SetAutoSafeAreaPadding(this, false);
    }

    private TopLevel Fenster => TopLevel.GetTopLevel(this)!;

    /// <summary>
    /// Im Hintergrund hat Android keine Zeichenfläche, und Avalonia misst dann mit 1×1 Pixel, ordnet aber in voller Größe an.
    /// Entsteht dabei eine neue Seite (automatische Sperre), blieben ihre Texte auch nach der Rückkehr 0 breit.
    /// </summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        if (availableSize.Width >= KleinsteFlaeche && availableSize.Height >= KleinsteFlaeche) _flaeche = availableSize;
        return base.MeasureOverride(_flaeche ?? availableSize);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        var schmal = e.NewSize.Width < SchmalUnter;
        if (schmal == _istSchmal) return;
        _istSchmal = schmal;
        Classes.Set("schmal", schmal);
        if (DataContext is WurzelModell modell) modell.Schmal = schmal;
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
        // Android meldet die Leisten schon, bevor die Skalierung bekannt ist. Danach neu rechnen.
        _fenster = Fenster;
        _fenster.ScalingChanged += SkalierungGeaendert;
        _fenster.BackRequested += ZurueckGefragt;
        // Jede Eingabe zählt als Aktivität für die automatische Sperre.
        _fenster.AddHandler(PointerPressedEvent, Aktiv, RoutingStrategies.Tunnel, handledEventsToo: true);
        _fenster.AddHandler(KeyDownEvent, Aktiv, RoutingStrategies.Tunnel, handledEventsToo: true);
        _fenster.AddHandler(PointerWheelChangedEvent, Aktiv, RoutingStrategies.Tunnel, handledEventsToo: true);
        if (App.Fensterdienst is { } dienst) dienst.Fenster = _fenster;
        RaenderSetzen(null);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_tastatur is not null) _tastatur.StateChanged -= TastaturGeaendert;
        if (_leisten is not null) _leisten.SafeAreaChanged -= LeistenGeaendert;
        if (_fenster is not null)
        {
            _fenster.ScalingChanged -= SkalierungGeaendert;
            _fenster.BackRequested -= ZurueckGefragt;
            _fenster.RemoveHandler(PointerPressedEvent, Aktiv);
            _fenster.RemoveHandler(KeyDownEvent, Aktiv);
            _fenster.RemoveHandler(PointerWheelChangedEvent, Aktiv);
        }
        base.OnDetachedFromVisualTree(e);
    }

    private void Aktiv(object? s, RoutedEventArgs e) => (DataContext as WurzelModell)?.Autosperre.Aktivitaet();

    private async void ZurueckGefragt(object? s, RoutedEventArgs e)
    {
        if (DataContext is not WurzelModell { KannZurueck: true } modell) return;
        e.Handled = true;
        await modell.Zurueck();
    }

    private void LeistenGeaendert(object? s, SafeAreaChangedArgs e) => NeuBerechnen();

    private void SkalierungGeaendert(object? s, EventArgs e) => NeuBerechnen();

    private void NeuBerechnen() =>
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
