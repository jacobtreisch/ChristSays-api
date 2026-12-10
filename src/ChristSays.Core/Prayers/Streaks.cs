namespace ChristSays.Core.Prayers;

public sealed record DayDto(string Date, bool Prayed);

public sealed record StreakDto(int Current, int Best, bool PrayedToday, int TotalDays, IReadOnlyList<DayDto> LastSevenDays);

public static class Streaks
{
    /// <summary>
    /// Days in a row ending today. A streak isn't broken until today is over, so if they haven't prayed yet
    /// today it counts back from yesterday.
    /// </summary>
    public static StreakDto Compute(IEnumerable<DateOnly> prayedDays, DateOnly today)
    {
        var days = prayedDays.Where(d => d <= today).ToHashSet();
        var prayedToday = days.Contains(today);

        var current = 0;
        for (var d = prayedToday ? today : today.AddDays(-1); days.Contains(d); d = d.AddDays(-1)) current++;

        var best = 0;
        var run = 0;
        DateOnly? previous = null;
        foreach (var d in days.Order())
        {
            run = previous is { } p && d == p.AddDays(1) ? run + 1 : 1;
            best = Math.Max(best, run);
            previous = d;
        }

        var week = Enumerable.Range(0, 7)
            .Select(i => today.AddDays(i - 6))
            .Select(d => new DayDto(d.ToString("yyyy-MM-dd"), days.Contains(d)))
            .ToList();
        return new StreakDto(current, Math.Max(best, current), prayedToday, days.Count, week);
    }
}
