using ChristSays.Core.Prayers;

namespace ChristSays.Tests;

public class StreakTests
{
    private static readonly DateOnly Today = new(2026, 12, 10);

    [Fact]
    public void Counts_days_in_a_row_ending_today()
    {
        var s = Streaks.Compute([Today, Today.AddDays(-1), Today.AddDays(-2), Today.AddDays(-5)], Today);
        Assert.Equal(3, s.Current);
        Assert.Equal(3, s.Best);
        Assert.True(s.PrayedToday);
        Assert.Equal(4, s.TotalDays);
    }

    [Fact]
    public void Streak_holds_until_today_is_over()
    {
        var s = Streaks.Compute([Today.AddDays(-1), Today.AddDays(-2)], Today);
        Assert.Equal(2, s.Current);
        Assert.False(s.PrayedToday);
    }

    [Fact]
    public void Missing_yesterday_breaks_the_streak()
    {
        var s = Streaks.Compute([Today.AddDays(-2), Today.AddDays(-3), Today.AddDays(-4), Today.AddDays(-5)], Today);
        Assert.Equal(0, s.Current);
        Assert.Equal(4, s.Best);
    }

    [Fact]
    public void Last_seven_days_run_oldest_to_today()
    {
        var s = Streaks.Compute([Today], Today);
        Assert.Equal(7, s.LastSevenDays.Count);
        Assert.Equal("2026-12-10", s.LastSevenDays[^1].Date);
        Assert.True(s.LastSevenDays[^1].Prayed);
        Assert.False(s.LastSevenDays[0].Prayed);
    }
}
