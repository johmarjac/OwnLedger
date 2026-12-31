using Buchhaltung.Application;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Buchhaltung.Presentation;

public sealed partial class HauptModell : ObservableObject
{
    private readonly ISeite[] _alle;
    private readonly Modulverwaltung _module;

    [ObservableProperty] private IReadOnlyList<ISeite> _seiten = [];
    [ObservableProperty] private ISeite? _aktuell;

    public HauptModell(IEnumerable<ISeite> seiten, Modulverwaltung module)
    {
        _alle = [.. seiten.OrderBy(s => s.Reihenfolge)];
        _module = module;
        _module.Geaendert += (_, _) => Aktualisieren();
        Aktualisieren();
    }

    private void Aktualisieren()
    {
        var bisher = Aktuell;
        Seiten = [.. _alle.Where(s => s.ModulId is null || _module.IstAktiv(s.ModulId))];
        Aktuell = bisher is not null && Seiten.Contains(bisher) ? bisher : Seiten.FirstOrDefault();
    }
}
