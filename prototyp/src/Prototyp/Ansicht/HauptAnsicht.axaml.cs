using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;

namespace Prototyp.Ansicht;

public partial class HauptAnsicht : UserControl
{
    private const double Schmal = 700;
    private bool? _istSchmal;
    private IInputPane? _tastatur;
    private IInsetsManager? _leisten;
    private TopLevel? _fenster;

    public HauptAnsicht()
    {
        InitializeComponent();
        TopLevel.SetAutoSafeAreaPadding(this, false);
    }

    private HauptModell Modell => (HauptModell)DataContext!;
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
        AlsTabelle.IsChecked = !schmal;
        DarstellungGewechselt(null, null);
    }

    private void DarstellungGewechselt(object? s, RoutedEventArgs? e)
    {
        Tabelle.IsVisible = AlsTabelle.IsChecked == true;
        Liste.IsVisible = !Tabelle.IsVisible;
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
        RaenderSetzen(null);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_tastatur is not null) _tastatur.StateChanged -= TastaturGeaendert;
        if (_leisten is not null) _leisten.SafeAreaChanged -= LeistenGeaendert;
        if (_fenster is not null) _fenster.ScalingChanged -= SkalierungGeaendert;
        base.OnDetachedFromVisualTree(e);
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

    private async void ScrollenMessen(object? s, RoutedEventArgs e)
    {
        if (Modell.Buchungen.Count == 0) { Modell.Meldung = "Zuerst einen Tresor anlegen."; return; }
        var tabelle = Tabelle.IsVisible;
        await Modell.PruefenAsync($"Scrollen ({(tabelle ? "Tabelle" : "Liste")})", async () =>
        {
            var liste = Modell.Buchungen;
            var bilder = new List<double>();
            var fertig = new TaskCompletionSource();
            var uhr = Stopwatch.StartNew();
            double letzte = 0;
            void Bild(TimeSpan _)
            {
                try
                {
                    var jetzt = uhr.Elapsed.TotalMilliseconds;
                    if (letzte > 0) bilder.Add(jetzt - letzte);
                    letzte = jetzt;
                    if (jetzt > 3000 || !IsEffectivelyVisible) { fertig.TrySetResult(); return; }
                    // Etwa zwei Zeilen je Bild, also ein zügiges Wischen.
                    var ziel = liste[Math.Min(liste.Count - 1, bilder.Count * 2)];
                    if (tabelle) Tabelle.ScrollIntoView(ziel, null); else Liste.ScrollIntoView(ziel);
                    Fenster.RequestAnimationFrame(Bild);
                }
                catch (Exception x) { fertig.TrySetException(x); }
            }
            Fenster.RequestAnimationFrame(Bild);
            await fertig.Task;
            bilder.Sort();
            return $"{bilder.Count / 3.0:F0} Bilder/s, 95 % der Bilder unter {bilder[(int)(bilder.Count * 0.95)]:F0} ms, längstes {bilder[^1]:F0} ms";
        });
        Modell.Meldung = Modell.Ergebnisse[^1].Detail;
    }

    private async void BildWaehlen(object? s, RoutedEventArgs e) => await Modell.PruefenAsync("Bild wählen", async () =>
    {
        var dateien = await Fenster.StorageProvider.OpenFilePickerAsync(new() { FileTypeFilter = [FilePickerFileTypes.ImageAll] });
        if (dateien.Count == 0) throw new OperationCanceledException();
        await using var strom = await dateien[0].OpenReadAsync();
        using var puffer = new MemoryStream();
        await strom.CopyToAsync(puffer);
        return await Modell.BelegPruefenAsync(puffer.ToArray());
    });

    private async void OrdnerWaehlen(object? s, RoutedEventArgs e)
    {
        IStorageFolder? ordner = null;
        if (!await Modell.PruefenAsync("Ordner wählen", async () =>
            {
                ordner = (await Fenster.StorageProvider.OpenFolderPickerAsync(new())).FirstOrDefault() ?? throw new OperationCanceledException();
                return ordner.Name;
            })) return;
        await Modell.OrdnerPruefenAsync(ordner!, "Ordnerzugriff");
        await Modell.PruefenAsync("Ordner merken", async () =>
        {
            var lesezeichen = await ordner!.SaveBookmarkAsync() ?? throw new NotSupportedException("Anbieter erlaubt keinen dauerhaften Zugriff.");
            await File.WriteAllTextAsync(Modell.LesezeichenPfad, lesezeichen);
            return "gemerkt";
        });
        Modell.Meldung = "Ordner geprüft, siehe Protokoll.";
    }

    private async void OrdnerErneut(object? s, RoutedEventArgs e)
    {
        if (!File.Exists(Modell.LesezeichenPfad)) { Modell.Meldung = "Noch kein Ordner gemerkt."; return; }
        IStorageFolder? ordner = null;
        if (await Modell.PruefenAsync("Gemerkten Ordner öffnen", async () =>
            {
                ordner = await Fenster.StorageProvider.OpenFolderBookmarkAsync(await File.ReadAllTextAsync(Modell.LesezeichenPfad))
                         ?? throw new UnauthorizedAccessException("Zugriff besteht nicht mehr.");
                return ordner.Name;
            }))
            await Modell.OrdnerPruefenAsync(ordner!, "Ordnerzugriff nach Neustart");
        Modell.Meldung = "Ordner geprüft, siehe Protokoll.";
    }

    private async void ProtokollKopieren(object? s, RoutedEventArgs e)
    {
        try
        {
            if (Fenster.Clipboard is { } ablage) await ablage.SetTextAsync(Modell.Bericht());
            Modell.Meldung = "Protokoll kopiert.";
        }
        catch (Exception x) { Modell.Meldung = "Kopieren fehlgeschlagen: " + x.Message; }
    }
}
