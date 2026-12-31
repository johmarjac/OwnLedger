namespace Buchhaltung.Application;

public sealed class Modulverwaltung
{
    private readonly Dictionary<string, IModul> _module;
    private readonly HashSet<string> _abgeschaltet = [];

    public Modulverwaltung(IEnumerable<IModul> module)
    {
        _module = [];
        foreach (var modul in module)
            if (!_module.TryAdd(modul.Id, modul))
                throw new InvalidOperationException($"Modulkennung ist doppelt vergeben: {modul.Id}");
    }

    public event EventHandler? Geaendert;

    public IReadOnlyCollection<IModul> Alle => _module.Values;

    public IEnumerable<IModul> Aktive => _module.Values.Where(m => !_abgeschaltet.Contains(m.Id));

    public bool IstAktiv(string id) => Finden(id) is not null && !_abgeschaltet.Contains(id);

    public void Schalten(string id, bool aktiv)
    {
        var modul = Finden(id) ?? throw new ArgumentException($"Unbekanntes Modul: {id}", nameof(id));
        if (modul.IstKern && !aktiv) throw new InvalidOperationException($"„{modul.Name}“ gehört zum Kern und bleibt aktiv.");
        if (aktiv ? _abgeschaltet.Remove(id) : _abgeschaltet.Add(id)) Geaendert?.Invoke(this, EventArgs.Empty);
    }

    private IModul? Finden(string id) => _module.GetValueOrDefault(id);
}
