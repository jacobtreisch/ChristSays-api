using ChristSays.Core.Bible;
using ChristSays.Core.Common;
using ChristSays.Core.Content;

namespace ChristSays.Core.Daily;

public sealed record DailyDto(string Date, int Number, string Title, string Reflection, string Prayer, PassageDto Passage, string Translation);

/// <summary>
/// Red Letter Daily: one saying of Jesus per calendar day, the same for everyone on that date, with a short
/// reflection and prayer. The app sends its own local date so the saying changes at the user's midnight.
/// </summary>
public sealed class DailyService(BibleRepository bible, TimeProvider clock)
{
    private static readonly DateOnly Epoch = new(2026, 1, 1);

    public static int IndexFor(DateOnly date, int count) => ((date.DayNumber - Epoch.DayNumber) % count + count) % count;

    /// <summary>Accepts the app's local date, up to a day either side of the server's (time zones), or today in UTC.</summary>
    public DateOnly ResolveDate(string? date)
    {
        var utcToday = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        if (string.IsNullOrWhiteSpace(date)) return utcToday;
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", out var d))
            throw AppException.BadRequest("bad_date", "Dates look like 2026-12-25.");
        // A phone a day ahead of UTC is normal; further ahead would let the app read sayings early.
        return d > utcToday.AddDays(1) ? utcToday.AddDays(1) : d;
    }

    public async Task<DailyDto> ForDateAsync(DateOnly date, CancellationToken ct)
    {
        var sayings = ContentLibrary.Sayings;
        var index = IndexFor(date, sayings.Count);
        var s = sayings[index];
        var r = s.Reference;
        var passage = await bible.PassageAsync(r.StartId, r.EndId, ct)
            ?? throw new AppException(503, "bible_loading", "The Bible text is still loading on the server. Try again in a minute.");
        return new DailyDto(date.ToString("yyyy-MM-dd"), index + 1, s.Title, s.Reflection, s.Prayer, passage, BibleRepository.Translation);
    }

    /// <summary>The sayings for the days before this one, newest first (today excluded).</summary>
    public async Task<IReadOnlyList<DailyDto>> RecentAsync(DateOnly today, int days, CancellationToken ct)
    {
        days = Math.Clamp(days, 1, 30);
        var list = new List<DailyDto>(days);
        for (var i = 1; i <= days; i++) list.Add(await ForDateAsync(today.AddDays(-i), ct));
        return list;
    }
}
