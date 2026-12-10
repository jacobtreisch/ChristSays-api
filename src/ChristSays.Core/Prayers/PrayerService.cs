using Dapper;
using ChristSays.Core.Bible;
using ChristSays.Core.Common;
using ChristSays.Core.Data;

namespace ChristSays.Core.Prayers;

public sealed record PrayerDto(
    Guid PrayerId, string Title, string? Details, string Category, DateTime CreatedAt, DateTime UpdatedAt,
    DateTime? LastPrayedAt, int PrayedCount, DateTime? AnsweredAt, string? AnswerNote, PassageDto? Verse);

public sealed record StatsDto(StreakDto Streak, int Praying, int Answered, int Saved);

/// <summary>The prayer journal: prayers, marking them answered, and the days someone prayed (for streaks).</summary>
public sealed class PrayerService(Db db, TimeProvider clock)
{
    public static readonly IReadOnlyList<string> Categories = ["family", "friends", "health", "work", "guidance", "gratitude", "faith", "world", "other"];

    public async Task<IReadOnlyList<PrayerDto>> ListAsync(Guid userId, string? status, CancellationToken ct)
    {
        var filter = (status ?? "praying").ToLowerInvariant() switch
        {
            "praying" or "active" => "AND AnsweredAt IS NULL",
            "answered" => "AND AnsweredAt IS NOT NULL",
            "all" => "",
            _ => throw AppException.BadRequest("bad_status", "Status is praying, answered or all."),
        };
        var order = filter.Contains("IS NOT NULL") ? "AnsweredAt DESC" : "CreatedAt DESC";
        await using var conn = await db.OpenAsync(ct);
        var rows = (await conn.QueryAsync<PrayerRow>($"""
            SELECT PrayerId, Title, Details, Category, CreatedAt, UpdatedAt, LastPrayedAt, PrayedCount, AnsweredAt, AnswerNote, VerseId
            FROM Prayers WHERE UserId = @userId AND ArchivedAt IS NULL {filter}
            ORDER BY {order}
            LIMIT 500
            """, new { userId })).ToList();
        return await ToDtosAsync(conn, rows);
    }

    public async Task<PrayerDto> GetAsync(Guid userId, Guid prayerId, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        return await GetAsync(conn, userId, prayerId);
    }

    public async Task<PrayerDto> CreateAsync(Guid userId, string? title, string? details, string? category, int? verseId, CancellationToken ct)
    {
        var (t, d, c) = Validate(title, details, category);
        var id = Guid.CreateVersion7();
        await using var conn = await db.OpenAsync(ct);
        await CheckVerseAsync(conn, verseId);
        await conn.ExecuteAsync("""
            INSERT INTO Prayers (PrayerId, UserId, Title, Details, Category, VerseId) VALUES (@id, @userId, @t, @d, @c, @verseId)
            """, new { id, userId, t, d, c, verseId });
        return await GetAsync(conn, userId, id);
    }

    public async Task<PrayerDto> UpdateAsync(Guid userId, Guid prayerId, string? title, string? details, string? category, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var current = await GetAsync(conn, userId, prayerId);
        var (t, d, c) = Validate(title ?? current.Title, details ?? current.Details, category ?? current.Category);
        await conn.ExecuteAsync("""
            UPDATE Prayers SET Title = @t, Details = @d, Category = @c, UpdatedAt = now() WHERE PrayerId = @prayerId AND UserId = @userId
            """, new { t, d, c, prayerId, userId });
        return await GetAsync(conn, userId, prayerId);
    }

    /// <summary>Marks a prayer answered, with an optional note on how. Answered false moves it back to praying.</summary>
    public async Task<PrayerDto> SetAnsweredAsync(Guid userId, Guid prayerId, bool answered, string? note, CancellationToken ct)
    {
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (note?.Length > 4000) throw AppException.BadRequest("too_long", "Keep the note under 4,000 characters.");
        await using var conn = await db.OpenAsync(ct);
        var n = await conn.ExecuteAsync("""
            UPDATE Prayers
               SET AnsweredAt = CASE WHEN @answered THEN COALESCE(AnsweredAt, now()) ELSE NULL END,
                   AnswerNote = CASE WHEN @answered THEN COALESCE(@note, AnswerNote) ELSE NULL END,
                   UpdatedAt = now()
             WHERE PrayerId = @prayerId AND UserId = @userId AND ArchivedAt IS NULL
            """, new { answered, note, prayerId, userId });
        if (n == 0) throw AppException.NotFound("That prayer isn't in your journal.");
        return await GetAsync(conn, userId, prayerId);
    }

    /// <summary>"I prayed for this": counts the prayer and marks the day for the streak.</summary>
    public async Task<PrayerDto> PrayedAsync(Guid userId, Guid prayerId, string? localDate, CancellationToken ct)
    {
        var day = ParseDay(localDate);
        await using var conn = await db.OpenAsync(ct);
        var n = await conn.ExecuteAsync("""
            UPDATE Prayers SET PrayedCount = PrayedCount + 1, LastPrayedAt = now() WHERE PrayerId = @prayerId AND UserId = @userId AND ArchivedAt IS NULL
            """, new { prayerId, userId });
        if (n == 0) throw AppException.NotFound("That prayer isn't in your journal.");
        await MarkDayAsync(conn, userId, day);
        return await GetAsync(conn, userId, prayerId);
    }

    public async Task DeleteAsync(Guid userId, Guid prayerId, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var n = await conn.ExecuteAsync("DELETE FROM Prayers WHERE PrayerId = @prayerId AND UserId = @userId", new { prayerId, userId });
        if (n == 0) throw AppException.NotFound("That prayer isn't in your journal.");
    }

    /// <summary>"I prayed today", without a particular prayer.</summary>
    public async Task<StatsDto> CheckInAsync(Guid userId, string? localDate, CancellationToken ct)
    {
        var day = ParseDay(localDate);
        await using (var conn = await db.OpenAsync(ct)) await MarkDayAsync(conn, userId, day);
        return await StatsAsync(userId, localDate, ct);
    }

    public async Task<StatsDto> StatsAsync(Guid userId, string? localDate, CancellationToken ct)
    {
        var today = ParseDay(localDate);
        await using var conn = await db.OpenAsync(ct);
        var days = await conn.QueryAsync<DateTime>("SELECT Day::timestamp FROM PrayerDays WHERE UserId = @userId ORDER BY Day", new { userId });
        var counts = await conn.QuerySingleAsync<(int Praying, int Answered, int Saved)>("""
            SELECT
              (SELECT COUNT(*)::int FROM Prayers WHERE UserId = @userId AND ArchivedAt IS NULL AND AnsweredAt IS NULL),
              (SELECT COUNT(*)::int FROM Prayers WHERE UserId = @userId AND ArchivedAt IS NULL AND AnsweredAt IS NOT NULL),
              (SELECT COUNT(*)::int FROM SavedVerses WHERE UserId = @userId)
            """, new { userId });
        return new StatsDto(Streaks.Compute(days.Select(DateOnly.FromDateTime), today), counts.Praying, counts.Answered, counts.Saved);
    }

    /// <summary>
    /// The app's local date (time zones mean it can be a day either side of the server's UTC date). Anything
    /// further off is refused, so a streak can't be filled in for past or future days.
    /// </summary>
    internal DateOnly ParseDay(string? localDate)
    {
        var utc = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        if (string.IsNullOrWhiteSpace(localDate)) return utc;
        if (!DateOnly.TryParseExact(localDate, "yyyy-MM-dd", out var d))
            throw AppException.BadRequest("bad_date", "Dates look like 2026-12-25.");
        if (d < utc.AddDays(-1) || d > utc.AddDays(1))
            throw AppException.BadRequest("bad_date", "Check the date and time on your phone.");
        return d;
    }

    private static async Task MarkDayAsync(Npgsql.NpgsqlConnection conn, Guid userId, DateOnly day) =>
        await conn.ExecuteAsync("INSERT INTO PrayerDays (UserId, Day) VALUES (@userId, @day::date) ON CONFLICT DO NOTHING",
            new { userId, day = day.ToString("yyyy-MM-dd") });

    private static async Task CheckVerseAsync(Npgsql.NpgsqlConnection conn, int? verseId)
    {
        if (verseId is null) return;
        if (await conn.ExecuteScalarAsync<int>("SELECT COUNT(*)::int FROM Verses WHERE VerseId = @verseId", new { verseId }) == 0)
            throw AppException.BadRequest("bad_verse", "That verse isn't in our Bible text.");
    }

    private static (string Title, string? Details, string Category) Validate(string? title, string? details, string? category)
    {
        var t = title?.Trim() ?? "";
        if (t.Length is 0 or > 200) throw AppException.BadRequest("bad_title", "Give the prayer a title of up to 200 characters.");
        var d = string.IsNullOrWhiteSpace(details) ? null : details.Trim();
        if (d?.Length > 8000) throw AppException.BadRequest("too_long", "Keep the details under 8,000 characters.");
        var c = (category ?? "other").Trim().ToLowerInvariant();
        if (!Categories.Contains(c)) c = "other";
        return (t, d, c);
    }

    private static async Task<PrayerDto> GetAsync(Npgsql.NpgsqlConnection conn, Guid userId, Guid prayerId)
    {
        var row = await conn.QuerySingleOrDefaultAsync<PrayerRow>("""
            SELECT PrayerId, Title, Details, Category, CreatedAt, UpdatedAt, LastPrayedAt, PrayedCount, AnsweredAt, AnswerNote, VerseId
            FROM Prayers WHERE PrayerId = @prayerId AND UserId = @userId AND ArchivedAt IS NULL
            """, new { prayerId, userId }) ?? throw AppException.NotFound("That prayer isn't in your journal.");
        return (await ToDtosAsync(conn, [row]))[0];
    }

    private static async Task<List<PrayerDto>> ToDtosAsync(Npgsql.NpgsqlConnection conn, List<PrayerRow> rows)
    {
        var verses = new Dictionary<int, PassageDto>();
        foreach (var id in rows.Where(r => r.VerseId is not null).Select(r => r.VerseId!.Value).Distinct())
        {
            var p = await BibleRepository.PassageAsync(conn, id, id);
            if (p is not null) verses[id] = p;
        }
        return rows.Select(r => new PrayerDto(r.PrayerId, r.Title, r.Details, r.Category, r.CreatedAt, r.UpdatedAt, r.LastPrayedAt, r.PrayedCount,
            r.AnsweredAt, r.AnswerNote, r.VerseId is { } v && verses.TryGetValue(v, out var p) ? p : null)).ToList();
    }

    private sealed class PrayerRow
    {
        public Guid PrayerId { get; set; }
        public string Title { get; set; } = "";
        public string? Details { get; set; }
        public string Category { get; set; } = "other";
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
        public DateTime? LastPrayedAt { get; set; }
        public int PrayedCount { get; set; }
        public DateTime? AnsweredAt { get; set; }
        public string? AnswerNote { get; set; }
        public int? VerseId { get; set; }
    }
}
