using System.Text.Json;
using Dapper;
using ChristSays.Core.Common;
using ChristSays.Core.Data;

namespace ChristSays.Core.Bible;

public sealed record VerseDto(int VerseId, string Book, string BookSlug, int Chapter, int Verse, string Text, bool HasJesusWords, IReadOnlyList<Segment> Segments);

/// <summary>One or more verses in a row, with a reference like "Matthew 11:28-30".</summary>
public sealed record PassageDto(string Reference, string BookSlug, int Chapter, int StartVerse, int EndVerse, int VerseId, int EndVerseId, string Text, IReadOnlyList<VerseDto> Verses);

public sealed record BookDto(int BookId, string Code, string Name, string Slug, string Testament, int Chapters, bool IsGospel);

public sealed record ChapterDto(BookDto Book, int Chapter, int? PreviousChapter, int? NextChapter, IReadOnlyList<VerseDto> Verses);

public sealed record BibleStatusDto(bool Loaded, int Verses, int JesusVerses, string Translation, DateTime? LoadedAt, string? LastError);

public sealed class BibleRepository(Db db)
{
    public const string Translation = "World English Bible";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<BibleStatusDto> StatusAsync(CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var counts = await conn.QuerySingleAsync<(int Verses, int Jesus)>(
            "SELECT COUNT(*)::int AS Verses, COUNT(JesusText)::int AS Jesus FROM Verses");
        var last = await conn.QuerySingleOrDefaultAsync<(DateTime? FinishedAt, string? Error)>(
            "SELECT FinishedAt, Error FROM BibleImports ORDER BY ImportId DESC LIMIT 1");
        var loadedAt = await conn.ExecuteScalarAsync<DateTime?>(
            "SELECT MAX(FinishedAt) FROM BibleImports WHERE Error IS NULL AND FinishedAt IS NOT NULL");
        return new BibleStatusDto(counts.Verses >= BibleImporter.ExpectedMinimumVerses, counts.Verses, counts.Jesus, Translation, loadedAt, last.Error);
    }

    public async Task<IReadOnlyList<BookDto>> BooksAsync(CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        var rows = await conn.QueryAsync<(int BookId, string Code, string Name, string Slug, string Testament, int Chapters)>(
            "SELECT BookId::int, Code::text, Name, Slug, Testament::text, Chapters::int FROM Books ORDER BY BookId");
        return rows.Select(r => ToBook(r.BookId, r.Code, r.Name, r.Slug, r.Testament, r.Chapters)).ToList();
    }

    public async Task<ChapterDto> ChapterAsync(string bookSlug, int chapter, CancellationToken ct)
    {
        var info = BibleBooks.FromSlug(bookSlug) ?? throw AppException.NotFound("We don't know that book.");
        await using var conn = await db.OpenAsync(ct);
        var chapters = await conn.ExecuteScalarAsync<int?>("SELECT Chapters::int FROM Books WHERE BookId = @BookId", new { info.BookId })
            ?? throw new AppException(503, "bible_loading", "The Bible text is still loading. Try again in a minute.");
        if (chapter < 1 || chapter > chapters) throw AppException.NotFound($"{info.Name} has {chapters} chapters.");

        var verses = await RangeAsync(conn, BibleBooks.VerseId(info.BookId, chapter, 0), BibleBooks.VerseId(info.BookId, chapter, 999));
        return new ChapterDto(
            ToBook(info.BookId, info.Code, info.Name, info.Slug, info.Testament, chapters.Value),
            chapter,
            chapter > 1 ? chapter - 1 : null,
            chapter < chapters ? chapter + 1 : null,
            verses);
    }

    /// <summary>Verses from start to end (inclusive). An end of 0 means just the start verse.</summary>
    public async Task<PassageDto?> PassageAsync(int startVerseId, int endVerseId, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        return await PassageAsync(conn, startVerseId, endVerseId);
    }

    internal static async Task<PassageDto?> PassageAsync(Npgsql.NpgsqlConnection conn, int startVerseId, int endVerseId)
    {
        if (endVerseId < startVerseId) endVerseId = startVerseId;
        var verses = await RangeAsync(conn, startVerseId, endVerseId);
        return verses.Count == 0 ? null : ToPassage(verses);
    }

    public static PassageDto ToPassage(IReadOnlyList<VerseDto> verses)
    {
        var first = verses[0];
        var last = verses[^1];
        var reference = first.Chapter == last.Chapter
            ? first.Verse == last.Verse ? $"{first.Book} {first.Chapter}:{first.Verse}" : $"{first.Book} {first.Chapter}:{first.Verse}-{last.Verse}"
            : $"{first.Book} {first.Chapter}:{first.Verse}-{last.Chapter}:{last.Verse}";
        return new PassageDto(reference, first.BookSlug, first.Chapter, first.Verse, last.Verse, first.VerseId, last.VerseId,
            string.Join(" ", verses.Select(v => v.Text)), verses);
    }

    internal static async Task<List<VerseDto>> RangeAsync(Npgsql.NpgsqlConnection conn, int from, int to)
    {
        var rows = await conn.QueryAsync<VerseRow>("""
            SELECT VerseId, Chapter::int AS Chapter, Verse::int AS Verse, Text, JesusText, Segments::text AS Segments
            FROM Verses WHERE VerseId BETWEEN @from AND @to ORDER BY VerseId
            """, new { from, to });
        return rows.Select(ToVerse).ToList();
    }

    internal static VerseDto ToVerse(VerseRow r)
    {
        var book = BibleBooks.FromId(r.VerseId / 1_000_000);
        var segments = JsonSerializer.Deserialize<List<Segment>>(r.Segments, Json) ?? [];
        return new VerseDto(r.VerseId, book.Name, book.Slug, r.Chapter, r.Verse, r.Text, r.JesusText is not null, segments);
    }

    private static BookDto ToBook(int id, string code, string name, string slug, string testament, int chapters) =>
        new(id, code.Trim(), name, slug, testament.Trim(), chapters, BibleBooks.Gospels.Contains(code.Trim()));

    internal sealed class VerseRow
    {
        public int VerseId { get; set; }
        public int Chapter { get; set; }
        public int Verse { get; set; }
        public string Text { get; set; } = "";
        public string? JesusText { get; set; }
        public string Segments { get; set; } = "[]";
    }
}
