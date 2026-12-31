using CommunityToolkit.Mvvm.ComponentModel;
using OwnLedger.Presentation.Grundlage;

namespace OwnLedger.Presentation.Navigation;

/// <summary>Basis der Seiten in der Navigation. Bearbeiten und Einzelansichten liegen als Unterseite darüber.</summary>
public abstract partial class Seite(IDialoge dialoge) : Modell(dialoge), ISeite
{
    public abstract string Titel { get; }
    public abstract string Symbol { get; }
    public abstract int Reihenfolge { get; }
    public virtual string? ModulId => null;

    [ObservableProperty] private Unterseite? _unterseite;

    /// <summary>Lädt die Daten neu, beim Anzeigen und nach Änderungen.</summary>
    public virtual void Laden() { }
}

public abstract partial class Unterseite(IDialoge dialoge) : Modell(dialoge)
{
    public abstract string Titel { get; }

    /// <summary>Hat der Benutzer etwas eingegeben, das beim Zurückgehen verloren ginge?</summary>
    public virtual bool Ungespeichert => false;

    public Action? BeimSchliessen { get; set; }

    protected void Schliessen() => BeimSchliessen?.Invoke();
}
