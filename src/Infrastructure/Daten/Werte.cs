using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using OwnLedger.Domain;

namespace OwnLedger.Infrastructure.Daten;

/// <summary>Gegenstück zu den Schreibregeln in <see cref="Arbeit"/>.</summary>
internal static class Werte
{
    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // Der Text steht nur in der verschlüsselten Datenbank, Umlaute bleiben deshalb lesbar.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        IgnoreReadOnlyProperties = true,
    };

    public static string AlsJson<T>(T wert) => JsonSerializer.Serialize(wert, Json);
    public static T AusJson<T>(string text) => JsonSerializer.Deserialize<T>(text, Json) ?? throw new JsonException();

    public static DateOnly Tag(this SqliteDataReader r, int i) => DateOnly.ParseExact(r.GetString(i), "yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static DateOnly? TagOderNull(this SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.Tag(i);
    public static DateTimeOffset Zeit(this SqliteDataReader r, int i) => DateTimeOffset.Parse(r.GetString(i), CultureInfo.InvariantCulture);
    public static long? ZahlOderNull(this SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetInt64(i);
    public static decimal Dezimal(this SqliteDataReader r, int i) => decimal.Parse(r.GetString(i), CultureInfo.InvariantCulture);
    public static Geldbetrag Betrag(this SqliteDataReader r, int i) => new(r.GetInt64(i));
    public static bool Ja(this SqliteDataReader r, int i) => r.GetInt64(i) != 0;
    public static T Aufzaehlung<T>(this SqliteDataReader r, int i) where T : struct, Enum => Enum.Parse<T>(r.GetString(i));
}
