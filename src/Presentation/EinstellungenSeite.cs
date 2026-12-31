using CommunityToolkit.Mvvm.ComponentModel;

namespace Buchhaltung.Presentation;

public sealed record Designoption(Design Wert, string Name);

public sealed partial class EinstellungenSeite(Designwahl designwahl) : ObservableObject, ISeite
{
    public string Titel => "Einstellungen";
    public string Symbol => "M3 6h10v2H3z M17 6h4v2h-4z M14 4h2v6h-2z M3 16h4v2H3z M11 16h10v2H11z M8 14h2v6H8z";
    public int Reihenfolge => 1000;
    public string? ModulId => null;

    public Designoption[] Designs { get; } =
        [new(Presentation.Design.System, "Wie im System"), new(Presentation.Design.Hell, "Hell"), new(Presentation.Design.Dunkel, "Dunkel")];

    [ObservableProperty] private string _meldung = "";

    public Designoption Design
    {
        get => Designs.First(d => d.Wert == designwahl.Aktuell);
        set
        {
            if (value is null || value.Wert == designwahl.Aktuell) return;
            try
            {
                designwahl.Aktuell = value.Wert;
                Meldung = "";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Meldung = "Die Einstellung konnte nicht gespeichert werden: " + e.Message;
            }
            OnPropertyChanged();
        }
    }

    public string Version { get; } = "Version " + typeof(EinstellungenSeite).Assembly.GetName().Version!.ToString(3) + ", freie Software unter GPLv3";
}
