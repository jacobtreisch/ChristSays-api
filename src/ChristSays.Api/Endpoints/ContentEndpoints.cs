using ChristSays.Core.Ask;
using ChristSays.Core.Bible;
using ChristSays.Core.Daily;

namespace ChristSays.Api.Endpoints;

/// <summary>The daily saying, Ask the Gospels and the Bible reader. None of these need an account.</summary>
internal static class ContentEndpoints
{
    public static void MapContentEndpoints(this RouteGroupBuilder api)
    {
        var daily = api.MapGroup("/daily").RequireRateLimiting("public");
        daily.MapGet("", async (string? date, DailyService s, CancellationToken ct) => await s.ForDateAsync(s.ResolveDate(date), ct));
        daily.MapGet("/recent", async (string? date, int? days, DailyService s, CancellationToken ct) =>
            await s.RecentAsync(s.ResolveDate(date), days ?? 7, ct));

        var ask = api.MapGroup("/ask").RequireRateLimiting("public");
        ask.MapGet("", (string? q, string? topic, AskService s, CancellationToken ct) => s.AskAsync(q, topic, ct));
        ask.MapGet("/topics", () => AskService.AllTopics());

        var bible = api.MapGroup("/bible").RequireRateLimiting("public");
        bible.MapGet("/status", (BibleRepository b, CancellationToken ct) => b.StatusAsync(ct));
        bible.MapGet("/books", (BibleRepository b, CancellationToken ct) => b.BooksAsync(ct));
        bible.MapGet("/{book}/{chapter:int}", (string book, int chapter, BibleRepository b, CancellationToken ct) => b.ChapterAsync(book, chapter, ct));
    }
}
