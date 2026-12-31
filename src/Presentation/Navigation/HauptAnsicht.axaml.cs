using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;

namespace OwnLedger.Presentation.Navigation;

public partial class HauptAnsicht : UserControl
{
    private bool? _schmal;

    public HauptAnsicht() => InitializeComponent();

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
