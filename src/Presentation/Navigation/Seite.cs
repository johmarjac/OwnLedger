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

    /// <summary>Diesen Text liest die Vorlesefunktion des Geräts.</summary>
    public override string ToString() => Titel;
}

public abstract partial class Unterseite(IDialoge dialoge) : Modell(dialoge)
{
    public abstract string Titel { get; }

    /// <summary>Hat der Benutzer etwas eingegeben, das beim Zurückgehen verloren ginge?</summary>
    public virtual bool Ungespeichert => false;

    public Action? BeimSchliessen { get; set; }

    /// <summary>Ersetzt diese Seite durch eine andere, von der Zurück wieder hierher führt, wenn sie <see cref="Vorher"/> nennt.</summary>
    public Action<Unterseite>? BeimWechseln { get; set; }

    public Unterseite? Vorher { get; init; }

    /// <summary>Wird bei jedem Anzeigen aufgerufen, auch nach der Rückkehr von einer anderen Unterseite.</summary>
    public virtual void Angezeigt() { }

    protected void Schliessen() => BeimSchliessen?.Invoke();
    protected void Wechseln(Unterseite ziel) => BeimWechseln?.Invoke(ziel);
}
