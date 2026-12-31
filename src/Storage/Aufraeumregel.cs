namespace OwnLedger.Storage;

/// <summary>
/// Welche Sicherungen bleiben: die sieben neuesten, danach je eine pro Woche für fünf Wochen und je eine pro Monat für ein Jahr.
/// Stände aus Konflikten bleiben mindestens 90 Tage.
/// </summary>
internal static class Aufraeumregel
{
    public static IReadOnlySet<T> Behalten<T>(IEnumerable<T> sicherungen, Func<T, DateTimeOffset> zeit, Func<T, bool> konflikt, DateTimeOffset jetzt)
    {
        var sortiert = sicherungen.OrderByDescending(zeit).ToList();
        var behalten = new HashSet<T>(sortiert.Take(7));
        behalten.UnionWith(sortiert.Where(s => konflikt(s) && zeit(s) > jetzt.AddDays(-90)));
        behalten.UnionWith(sortiert.Where(s => zeit(s) > jetzt.AddDays(-35)).GroupBy(s => zeit(s).UtcDateTime.Date.AddDays(-(((int)zeit(s).UtcDateTime.DayOfWeek + 6) % 7))).Select(g => g.First()));
        behalten.UnionWith(sortiert.Where(s => zeit(s) > jetzt.AddYears(-1)).GroupBy(s => (zeit(s).UtcDateTime.Year, zeit(s).UtcDateTime.Month)).Select(g => g.First()));
        return behalten;
    }
}
