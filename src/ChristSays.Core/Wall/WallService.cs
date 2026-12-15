using Dapper;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using ChristSays.Core.Common;
using ChristSays.Core.Data;
using ChristSays.Core.Email;

namespace ChristSays.Core.Wall;

/// <summary>A prayer request on the wall. AuthorName is the author's first name, or null when they posted anonymously.</summary>
public sealed record WallPostDto(
    Guid PostId, string Body, string? AuthorName, bool Anonymous, bool IsMine, int PrayingCount, bool IPrayed, DateTime CreatedAt, bool Hidden);

public sealed record BlockDto(Guid BlockId, string Label, DateTime CreatedAt);

public sealed record ReportedPostDto(
    Guid PostId, string Body, Guid AuthorId, string AuthorName, string? AuthorEmail, bool Anonymous, int ReportCount,
    IReadOnlyList<string> Reasons, DateTime CreatedAt, bool Hidden);

/// <summary>
/// The prayer wall: people post a short prayer request (with their first name or anonymously) and others tap
/// "Praying". There are no comments. Apple requires a way to report posts and block people in any app with
/// posts from users, and for reports to be acted on, so a post is hidden from the reporter at once and from
/// everyone once <see cref="HideAfterReports"/> people report it, and an admin can review it.
/// </summary>
public sealed class WallService(Db db, IEmailSender email, IOptions<AppOptions> app, ILogger<WallService> logger)
{
    public const int MaxLength = 500;
    public const int PageSize = 30;
    public const int PostsPerDay = 5;
    public const int HideAfterReports = 3;
    public static readonly IReadOnlyList<string> ReportReasons = ["spam", "offensive", "harassment", "not_a_prayer", "other"];

    private const string Columns = """
        p.PostId, p.Body, p.Anonymous, p.UserId = @me AS IsMine, p.PrayingCount, p.CreatedAt, p.HiddenAt IS NOT NULL AS Hidden,
        CASE WHEN p.Anonymous THEN NULL ELSE split_part(btrim(u.DisplayName), ' ', 1) END AS AuthorName,
        EXISTS (SELECT 1 FROM WallPraying w WHERE w.PostId = p.PostId AND w.UserId = @me) AS IPrayed
        """;

    /// <summary>What this person may see: not hidden (unless it's theirs), not reported by them, and nobody blocked either way.</summary>
    private const string Visible = """
        (p.HiddenAt IS NULL OR p.UserId = @me)
        AND NOT EXISTS (SELECT 1 FROM WallReports r WHERE r.PostId = p.PostId AND r.ReporterId = @me)
        AND NOT EXISTS (SELECT 1 FROM UserBlocks b
                        WHERE (b.BlockerId = @me AND b.BlockedId = p.UserId) OR (b.BlockerId = p.UserId AND b.BlockedId = @me))
        """;

    /// <summary>Newest first, a page at a time. Before is the CreatedAt of the last post already shown.</summary>
    public async Task<IReadOnlyList<WallPostDto>> ListAsync(Guid me, string? before, bool mine, CancellationToken ct)
    {
        // A DateTimeOffset, so Npgsql sends it as timestamptz.
        DateTimeOffset? cursor = null;
        if (!string.IsNullOrWhiteSpace(before))
        {
            if (!DateTimeOffset.TryParse(before, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var b))
                throw AppException.BadRequest("bad_cursor", "That page marker isn't a date.");
            cursor = b.ToUniversalTime();
        }
        await using var conn = await db.OpenAsync(ct);
        var rows = await conn.QueryAsync<PostRow>($"""
            SELECT {Columns}
            FROM WallPosts p JOIN Users u ON u.UserId = p.UserId
            WHERE {Visible}
              AND (CAST(@cursor AS timestamptz) IS NULL OR p.CreatedAt < CAST(@cursor AS timestamptz))
              AND (NOT @mine OR p.UserId = @me)
            ORDER BY p.CreatedAt DESC
            LIMIT {PageSize}
            """, new { me, cursor, mine });
        return rows.Select(r => r.ToDto()).ToList();
    }

    public async Task<WallPostDto> CreateAsync(Guid me, string? body, bool anonymous, CancellationToken ct)
    {
        var text = Clean(body);
        if (text.Length == 0) throw AppException.BadRequest("empty", "Write what you'd like prayer for.");
        if (text.Length > MaxLength) throw AppException.BadRequest("too_long", $"Keep it under {MaxLength} characters.");
        if (WallFilter.Problem(text) is { } problem) throw AppException.BadRequest("not_allowed", problem);

        await using var conn = await db.OpenAsync(ct);
        var today = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*)::int FROM WallPosts WHERE UserId = @me AND CreatedAt > now() - interval '1 day'", new { me });
        if (today >= PostsPerDay)
            throw new AppException(429, "too_many", $"You can post {PostsPerDay} prayer requests a day. Try again tomorrow.");

        var id = Guid.CreateVersion7();
        await conn.ExecuteAsync("INSERT INTO WallPosts (PostId, UserId, Body, Anonymous) VALUES (@id, @me, @text, @anonymous)",
            new { id, me, text, anonymous });
        return await GetAsync(conn, me, id);
    }

    /// <summary>Takes your own post down.</summary>
    public async Task DeleteAsync(Guid me, Guid postId, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var n = await conn.ExecuteAsync("DELETE FROM WallPosts WHERE PostId = @postId AND UserId = @me", new { postId, me });
        if (n == 0) throw AppException.NotFound("That post isn't yours, or it's already gone.");
    }

    /// <summary>"Praying" for a post (praying true), or taking it back. Safe to send twice.</summary>
    public async Task<WallPostDto> SetPrayingAsync(Guid me, Guid postId, bool praying, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        await GetAsync(conn, me, postId); // must be a post this person can see
        await using var tx = await conn.BeginTransactionAsync(ct);
        var changed = praying
            ? await conn.ExecuteAsync("INSERT INTO WallPraying (PostId, UserId) VALUES (@postId, @me) ON CONFLICT DO NOTHING", new { postId, me }, tx)
            : await conn.ExecuteAsync("DELETE FROM WallPraying WHERE PostId = @postId AND UserId = @me", new { postId, me }, tx);
        if (changed > 0)
            await conn.ExecuteAsync("UPDATE WallPosts SET PrayingCount = GREATEST(PrayingCount + @delta, 0) WHERE PostId = @postId",
                new { postId, delta = praying ? 1 : -1 }, tx);
        await tx.CommitAsync(ct);
        return await GetAsync(conn, me, postId);
    }

    /// <summary>Reports a post. It disappears for the reporter now, and for everyone once enough people report it.</summary>
    public async Task ReportAsync(Guid me, Guid postId, string? reason, CancellationToken ct)
    {
        var why = (reason ?? "other").Trim().ToLowerInvariant();
        if (!ReportReasons.Contains(why)) why = "other";
        await using var conn = await db.OpenAsync(ct);
        var post = await GetAsync(conn, me, postId);
        if (post.IsMine) throw AppException.BadRequest("own_post", "You can delete your own post instead.");

        await using var tx = await conn.BeginTransactionAsync(ct);
        var added = await conn.ExecuteAsync(
            "INSERT INTO WallReports (PostId, ReporterId, Reason) VALUES (@postId, @me, @why) ON CONFLICT DO NOTHING", new { postId, me, why }, tx);
        var hidNow = false;
        if (added > 0)
        {
            hidNow = await conn.ExecuteScalarAsync<bool>($"""
                UPDATE WallPosts
                   SET ReportCount = ReportCount + 1,
                       HiddenAt = CASE WHEN HiddenAt IS NULL AND ReviewedAt IS NULL AND ReportCount + 1 >= {HideAfterReports} THEN now() ELSE HiddenAt END
                 WHERE PostId = @postId
                RETURNING HiddenAt IS NOT NULL AND ReportCount = {HideAfterReports}
                """, new { postId }, tx);
        }
        await tx.CommitAsync(ct);
        if (added > 0) await TellModeratorAsync(post, why, hidNow, ct);
    }

    /// <summary>Blocks whoever wrote this post. Their posts disappear for you, and yours for them.</summary>
    public async Task<BlockDto> BlockAuthorAsync(Guid me, Guid postId, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var post = await GetAsync(conn, me, postId);
        if (post.IsMine) throw AppException.BadRequest("own_post", "That's your own post.");
        var author = await conn.ExecuteScalarAsync<Guid>("SELECT UserId FROM WallPosts WHERE PostId = @postId", new { postId });
        var label = post.Anonymous || string.IsNullOrWhiteSpace(post.AuthorName) ? "Someone who posted anonymously" : post.AuthorName!;
        await conn.ExecuteAsync("""
            INSERT INTO UserBlocks (BlockId, BlockerId, BlockedId, Label) VALUES (@id, @me, @author, @label)
            ON CONFLICT (BlockerId, BlockedId) DO NOTHING
            """, new { id = Guid.CreateVersion7(), me, author, label });
        return await conn.QuerySingleAsync<BlockDto>(
            "SELECT BlockId, Label, CreatedAt FROM UserBlocks WHERE BlockerId = @me AND BlockedId = @author", new { me, author });
    }

    public async Task<IReadOnlyList<BlockDto>> BlocksAsync(Guid me, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        return (await conn.QueryAsync<BlockDto>(
            "SELECT BlockId, Label, CreatedAt FROM UserBlocks WHERE BlockerId = @me ORDER BY CreatedAt DESC", new { me })).ToList();
    }

    public async Task UnblockAsync(Guid me, Guid blockId, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        await conn.ExecuteAsync("DELETE FROM UserBlocks WHERE BlockId = @blockId AND BlockerId = @me", new { blockId, me });
    }

    // ===== For admins =====

    /// <summary>Posts with reports that no admin has looked at yet, most reported first.</summary>
    public async Task<IReadOnlyList<ReportedPostDto>> ReportedAsync(CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var rows = await conn.QueryAsync<ReportedRow>("""
            SELECT p.PostId, p.Body, p.UserId AS AuthorId, u.DisplayName AS AuthorName, u.Email::text AS AuthorEmail, p.Anonymous,
                   p.ReportCount, p.CreatedAt, p.HiddenAt IS NOT NULL AS Hidden,
                   (SELECT string_agg(DISTINCT r.Reason, ',') FROM WallReports r WHERE r.PostId = p.PostId) AS Reasons
            FROM WallPosts p JOIN Users u ON u.UserId = p.UserId
            WHERE p.ReportCount > 0 AND p.ReviewedAt IS NULL
            ORDER BY p.ReportCount DESC, p.CreatedAt DESC
            LIMIT 200
            """);
        return rows.Select(r => new ReportedPostDto(r.PostId, r.Body, r.AuthorId, r.AuthorName, r.AuthorEmail, r.Anonymous, r.ReportCount,
            (r.Reasons ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries), r.CreatedAt, r.Hidden)).ToList();
    }

    /// <summary>An admin's decision on a reported post: keep it up (later reports won't hide it again) or take it down.</summary>
    public async Task ReviewAsync(Guid postId, bool keep, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var n = keep
            ? await conn.ExecuteAsync("UPDATE WallPosts SET HiddenAt = NULL, ReviewedAt = now() WHERE PostId = @postId", new { postId })
            : await conn.ExecuteAsync("UPDATE WallPosts SET HiddenAt = COALESCE(HiddenAt, now()), ReviewedAt = now() WHERE PostId = @postId", new { postId });
        if (n == 0) throw AppException.NotFound("No such post.");
    }

    // ===== Helpers =====

    private static async Task<WallPostDto> GetAsync(NpgsqlConnection conn, Guid me, Guid postId)
    {
        var row = await conn.QuerySingleOrDefaultAsync<PostRow>($"""
            SELECT {Columns}
            FROM WallPosts p JOIN Users u ON u.UserId = p.UserId
            WHERE p.PostId = @postId AND {Visible}
            """, new { me, postId }) ?? throw AppException.NotFound("That prayer request isn't on the wall anymore.");
        return row.ToDto();
    }

    /// <summary>Trims the text and closes up runs of blank lines.</summary>
    internal static string Clean(string? body)
    {
        var text = (body ?? "").Replace("\r\n", "\n").Trim();
        while (text.Contains("\n\n\n")) text = text.Replace("\n\n\n", "\n\n");
        return text;
    }

    private async Task TellModeratorAsync(WallPostDto post, string reason, bool hidden, CancellationToken ct)
    {
        var to = app.Value.ModerationEmail;
        if (string.IsNullOrWhiteSpace(to)) return;
        var status = hidden ? $"It has now been reported {HideAfterReports} times and is hidden from the wall." : "It is still on the wall.";
        var text = $"""
            A prayer wall post was reported ({reason}).
            {status}

            "{post.Body}"

            Post {post.PostId}. To review it, call GET /api/v1/admin/wall/reports with an admin account, then
            POST /api/v1/admin/wall/{post.PostId}/keep or /remove.
            """;
        try
        {
            await email.SendAsync(new EmailMessage(to, "Christ Says: a prayer wall post was reported", text,
                $"<pre style=\"font-family:sans-serif;white-space:pre-wrap\">{System.Net.WebUtility.HtmlEncode(text)}</pre>"), ct);
        }
        catch (Exception ex)
        {
            // The report is saved either way; a failed email shouldn't fail it.
            logger.LogWarning(ex, "Couldn't email the moderator about a reported post.");
        }
    }

    private sealed class PostRow
    {
        public Guid PostId { get; set; }
        public string Body { get; set; } = "";
        public bool Anonymous { get; set; }
        public bool IsMine { get; set; }
        public int PrayingCount { get; set; }
        public DateTime CreatedAt { get; set; }
        public bool Hidden { get; set; }
        public string? AuthorName { get; set; }
        public bool IPrayed { get; set; }

        public WallPostDto ToDto() => new(PostId, Body, Anonymous ? null : AuthorName, Anonymous, IsMine, PrayingCount, IPrayed, CreatedAt, Hidden);
    }

    private sealed class ReportedRow
    {
        public Guid PostId { get; set; }
        public string Body { get; set; } = "";
        public Guid AuthorId { get; set; }
        public string AuthorName { get; set; } = "";
        public string? AuthorEmail { get; set; }
        public bool Anonymous { get; set; }
        public int ReportCount { get; set; }
        public DateTime CreatedAt { get; set; }
        public bool Hidden { get; set; }
        public string? Reasons { get; set; }
    }
}
