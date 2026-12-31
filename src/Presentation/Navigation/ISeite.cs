namespace OwnLedger.Presentation.Navigation;

/// <summary>Ein Eintrag der Navigation. Module steuern ihre Seiten über die Dependency Injection bei.</summary>
public interface ISeite : System.ComponentModel.INotifyPropertyChanged
{
    string Titel { get; }

    /// <summary>Pfaddaten des Symbols, 24 x 24.</summary>
    string Symbol { get; }

    int Reihenfolge { get; }

    /// <summary>Zugehöriges Modul, null für Seiten, die immer sichtbar sind.</summary>
    string? ModulId { get; }

    Unterseite? Unterseite { get; set; }

    void Laden();
}
