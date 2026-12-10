using Dapper;
using ChristSays.Core.Bible;
using ChristSays.Core.Common;
using ChristSays.Core.Data;

namespace ChristSays.Core.Saved;

public sealed record SavedDto(int VerseId, DateTime SavedAt, string? Note, PassageDto Passage);

/// <summary>Verses and passages someone keeps, from the daily saying, Ask the Gospels or reading.</summary>
public sealed class SavedService(Db db)
{
    public async Task<IReadOnlyList<SavedDto>> ListAsync(Guid userId, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var rows = await conn.QueryAsync<(int VerseId, int? EndVerseId, DateTime SavedAt, string? Note)>(
            "SELECT VerseId, EndVerseId, SavedAt, Note FROM SavedVerses WHERE UserId = @userId ORDER BY SavedAt DESC LIMIT 500", new { userId });
        var list = new List<SavedDto>();
        foreach (var r in rows)
        {
            var p = await BibleRepository.PassageAsync(conn, r.VerseId, r.EndVerseId ?? r.VerseId);
            if (p is not null) list.Add(new SavedDto(r.VerseId, r.SavedAt, r.Note, p));
        }
        return list;
    }

    public async Task SaveAsync(Guid userId, int verseId, int? endVerseId, string? note, CancellationToken ct)
    {
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (note?.Length > 2000) throw AppException.BadRequest("too_long", "Keep the note under 2,000 characters.");
        // A passage stays within one chapter and runs forward.
        if (endVerseId is { } end && (end < verseId || end / 1000 != verseId / 1000)) endVerseId = null;
        if (endVerseId == verseId) endVerseId = null;

        await using var conn = await db.OpenAsync(ct);
        if (await conn.ExecuteScalarAsync<int>("SELECT COUNT(*)::int FROM Verses WHERE VerseId = @verseId", new { verseId }) == 0)
            throw AppException.NotFound("That verse isn't in our Bible text.");
        await conn.ExecuteAsync("""
            INSERT INTO SavedVerses (UserId, VerseId, EndVerseId, Note) VALUES (@userId, @verseId, @endVerseId, @note)
            ON CONFLICT (UserId, VerseId) DO UPDATE SET EndVerseId = EXCLUDED.EndVerseId, Note = COALESCE(EXCLUDED.Note, SavedVerses.Note)
            """, new { userId, verseId, endVerseId, note });
    }

    public async Task RemoveAsync(Guid userId, int verseId, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        await conn.ExecuteAsync("DELETE FROM SavedVerses WHERE UserId = @userId AND VerseId = @verseId", new { userId, verseId });
    }

    public async Task<IReadOnlyList<int>> SavedIdsAsync(Guid userId, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        return (await conn.QueryAsync<int>("SELECT VerseId FROM SavedVerses WHERE UserId = @userId", new { userId })).ToList();
    }
}
