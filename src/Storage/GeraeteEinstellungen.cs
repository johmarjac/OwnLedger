using System.Text.Json;
using System.Text.Json.Serialization;
using Buchhaltung.Application;

namespace Buchhaltung.Storage;

public sealed partial class GeraeteEinstellungen(Datenordner ordner) : IGeraeteEinstellungen
{
    private readonly string _pfad = Path.Combine(ordner.Pfad, "geraet.json");
    private readonly Lock _sperre = new();
    private Dictionary<string, string>? _werte;

    public string? Lesen(string schluessel)
    {
        lock (_sperre) return Werte().GetValueOrDefault(schluessel);
    }

    public void Schreiben(string schluessel, string wert)
    {
        lock (_sperre)
        {
            var neu = new Dictionary<string, string>(Werte()) { [schluessel] = wert };
            Directory.CreateDirectory(ordner.Pfad);
            // Erst vollständig schreiben, dann ersetzen: ein Absturz hinterlässt nie eine halbe Datei.
            File.WriteAllText(_pfad + ".neu", JsonSerializer.Serialize(neu, Json.Default.DictionaryStringString));
            File.Move(_pfad + ".neu", _pfad, overwrite: true);
            _werte = neu;
        }
    }

    private Dictionary<string, string> Werte()
    {
        if (_werte is not null) return _werte;
        try
        {
            _werte = File.Exists(_pfad) ? JsonSerializer.Deserialize(File.ReadAllText(_pfad), Json.Default.DictionaryStringString) : null;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // Unlesbare Geräteeinstellungen dürfen den Start nicht verhindern, dann gelten die Vorgaben.
        }
        return _werte ??= [];
    }

    [JsonSerializable(typeof(Dictionary<string, string>))]
    private sealed partial class Json : JsonSerializerContext;
}
