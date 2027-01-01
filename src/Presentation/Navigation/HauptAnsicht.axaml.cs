using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;

namespace OwnLedger.Presentation.Navigation;

public partial class HauptAnsicht : UserControl
{
    private bool? _schmal;

    public HauptAnsicht()
    {
        InitializeComponent();
        // Tippen auf den schon gewählten Eintrag ändert die Auswahl nicht, soll aber eine Ebene zurückführen.
        // Loslassen statt Tapped, weil ein etwas längerer Druck nicht als Tippen gilt.
        ISeite? vorher = null;
        Eintraege.AddHandler(PointerPressedEvent, (_, _) => vorher = Eintraege.SelectedItem as ISeite, RoutingStrategies.Tunnel);
        Eintraege.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (vorher is null || Eintraege.ContainerFromItem(vorher) is not { } eintrag || !new Rect(eintrag.Bounds.Size).Contains(e.GetPosition(eintrag))) return;
            if (DataContext is HauptModell { KannZurueck: true } modell) modell.ZurueckGehenCommand.Execute(null);
        }, handledEventsToo: true);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        var schmal = e.NewSize.Width < WurzelAnsicht.SchmalUnter;
        if (schmal == _schmal) return;
        _schmal = schmal;
        DockPanel.SetDock(Leiste, schmal ? Dock.Bottom : Dock.Left);
        Eintraege.ItemsPanel = new FuncTemplate<Panel?>(() => schmal ? new UniformGrid { Rows = 1 } : new StackPanel());
    }
}
