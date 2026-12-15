using ChristSays.Core.Ask;
using ChristSays.Core.Bible;
using ChristSays.Core.Content;
using ChristSays.Core.Daily;

namespace ChristSays.Tests;

public class ContentTests
{
    [Fact]
    public void Every_daily_saying_points_at_a_real_gospel_passage()
    {
        Assert.Equal(366, ContentLibrary.Sayings.Count); // a year of days, leap day included
        foreach (var s in ContentLibrary.Sayings)
        {
            var r = s.Reference;
            Assert.NotNull(BibleBooks.FromCode(r.BookCode));
            Assert.Contains(r.BookCode, BibleBooks.Gospels);
            Assert.True(r.EndVerse >= r.StartVerse, s.Ref);
            Assert.True(r.EndVerse - r.StartVerse <= 12, $"{s.Ref} is too long for a daily saying");
            Assert.False(string.IsNullOrWhiteSpace(s.Title));
            Assert.True(s.Reflection.Length > 80, $"{s.Ref} needs a fuller reflection");
            Assert.False(string.IsNullOrWhiteSpace(s.Prayer));
        }
    }

    [Fact]
    public void Daily_sayings_are_not_repeated()
    {
        var dupes = ContentLibrary.Sayings.GroupBy(s => s.Ref).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.Empty(dupes);
    }

    [Fact]
    public void Topics_are_unique_and_their_passages_parse()
    {
        Assert.Equal(ContentLibrary.Topics.Count, ContentLibrary.Topics.Select(t => t.Slug).Distinct().Count());
        foreach (var t in ContentLibrary.Topics)
        {
            Assert.NotEmpty(t.Keywords);
            Assert.NotEmpty(t.Passages);
            foreach (var r in t.References) Assert.NotNull(BibleBooks.FromCode(r.BookCode));
        }
    }

    [Fact]
    public void Each_day_gets_the_next_saying_and_the_list_wraps()
    {
        var count = ContentLibrary.Sayings.Count;
        var day = new DateOnly(2026, 1, 1);
        Assert.Equal(0, DailyService.IndexFor(day, count));
        Assert.Equal(1, DailyService.IndexFor(day.AddDays(1), count));
        Assert.Equal(0, DailyService.IndexFor(day.AddDays(count), count));
        Assert.Equal(count - 1, DailyService.IndexFor(day.AddDays(-1), count));
    }

    [Fact]
    public void Verse_ids_round_trip()
    {
        var john = BibleBooks.FromCode("JHN")!;
        var id = BibleBooks.VerseId(john.BookId, 14, 27);
        Assert.Equal(((int)john.BookId, 14, 27), BibleBooks.Split(id));
        Assert.Equal("JHN", BibleBooks.FromSlug("john")!.Code);
        Assert.Equal(66, BibleBooks.All.Count);
    }

    [Fact]
    public void References_parse_single_verses_and_ranges()
    {
        Assert.Equal(new VerseRef("MAT", 11, 28, 30), VerseRef.Parse("MAT 11:28-30"));
        Assert.Equal(new VerseRef("JHN", 14, 27, 27), VerseRef.Parse("JHN 14:27"));
    }
}
