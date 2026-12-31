using Avalonia.Controls;

namespace OwnLedger.Presentation.Sperre;

public partial class SperrAnsicht : UserControl
{
    public SperrAnsicht() => InitializeComponent();

    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // Am PC sofort lostippen. Auf dem Handy würde die Tastatur die Biometrie-Abfrage stören.
        if (!OperatingSystem.IsAndroid()) Avalonia.Threading.Dispatcher.UIThread.Post(() => PasswortFeld.Focus());
    }
}
