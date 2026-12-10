using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using ChristSays.Core.Data;

namespace ChristSays.Core.Bible;

public sealed record ImportResult(int Books, int Verses, int JesusVerses);

/// <summary>
/// Loads the World English Bible into Postgres from eBible.org's USFM zip (or a local copy of it).
/// Safe to run again: books and verses are updated in place, so saved verses and prayers keep their links.
/// </summary>
public sealed class BibleImporter(Db db, IHttpClientFactory http, IOptions<BibleOptions> options, ILogger<BibleImporter> logger)
{
    /// <summary>The Protestant Bible has 31,102 verses; a little less allows for verses an edition leaves out.</summary>
    public const int ExpectedMinimumVerses = 31_000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<bool> IsLoadedAsync(CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        return await conn.ExecuteScalarAsync<int>("SELECT COUNT(*)::int FROM Verses") >= ExpectedMinimumVerses;
    }

    public async Task<ImportResult> ImportAsync(CancellationToken ct)
    {
        var source = options.Value.SourceUrl;
        await using var conn = await db.OpenAsync(ct);
        var importId = await conn.ExecuteScalarAsync<int>("INSERT INTO BibleImports (Source) VALUES (@source) RETURNING ImportId", new { source });
        try
        {
            logger.LogInformation("Loading the Bible text from {Source}", source);
            await using var zip = await OpenSourceAsync(source, ct);
            var result = await ImportZipAsync(zip, ct);
            await conn.ExecuteAsync("UPDATE BibleImports SET FinishedAt = now(), VerseCount = @Verses, JesusVerseCount = @JesusVerses WHERE ImportId = @importId",
                new { result.Verses, result.JesusVerses, importId });
            logger.LogInformation("Bible loaded: {Books} books, {Verses} verses, {Jesus} with words of Jesus.", result.Books, result.Verses, result.JesusVerses);
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await conn.ExecuteAsync("UPDATE BibleImports SET FinishedAt = now(), Error = @error WHERE ImportId = @importId",
                new { error = ex.Message, importId });
            throw;
        }
    }

    private async Task<Stream> OpenSourceAsync(string source, CancellationToken ct)
    {
        if (!source.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !source.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return File.OpenRead(source);

        var client = http.CreateClient("bible");
        var bytes = await client.GetByteArrayAsync(source, ct);
        return new MemoryStream(bytes);
    }

    /// <summary>Reads every book in the zip and writes it to the database in one transaction.</summary>
    public async Task<ImportResult> ImportZipAsync(Stream zipStream, CancellationToken ct)
    {
        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read);
        var books = new Dictionary<string, IReadOnlyList<ParsedVerse>>();
        foreach (var entry in archive.Entries)
        {
            var ext = Path.GetExtension(entry.Name);
            if (!ext.Equals(".usfm", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".sfm", StringComparison.OrdinalIgnoreCase)) continue;
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            var usfm = await reader.ReadToEndAsync(ct);
            var code = UsfmParser.BookCode(usfm);
            if (code is null || BibleBooks.FromCode(code) is null) continue; // front matter, glossary and so on
            books[code] = UsfmParser.Parse(usfm);
        }
        if (books.Count == 0) throw new InvalidDataException("The download had no Bible books in it.");
        return await SaveAsync(books, ct);
    }

    internal async Task<ImportResult> SaveAsync(IReadOnlyDictionary<string, IReadOnlyList<ParsedVerse>> books, CancellationToken ct)
    {
        await using var conn = await db.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        foreach (var (code, verses) in books)
        {
            var info = BibleBooks.FromCode(code)!;
            var chapters = verses.Count == 0 ? 0 : verses.Max(v => v.Chapter);
            await conn.ExecuteAsync("""
                INSERT INTO Books (BookId, Code, Name, Slug, Testament, Chapters) VALUES (@BookId, @Code, @Name, @Slug, @Testament, @chapters)
                ON CONFLICT (BookId) DO UPDATE SET Code = EXCLUDED.Code, Name = EXCLUDED.Name, Slug = EXCLUDED.Slug,
                    Testament = EXCLUDED.Testament, Chapters = EXCLUDED.Chapters
                """, new { info.BookId, info.Code, info.Name, info.Slug, info.Testament, chapters = (short)chapters }, tx);
        }

        await conn.ExecuteAsync("""
            CREATE TEMP TABLE VerseLoad (VerseId int, BookId smallint, Chapter smallint, Verse smallint, Text text, JesusText text, Segments jsonb) ON COMMIT DROP
            """, transaction: tx);

        var total = 0;
        var jesus = 0;
        await using (var copy = await conn.BeginBinaryImportAsync(
            "COPY VerseLoad (VerseId, BookId, Chapter, Verse, Text, JesusText, Segments) FROM STDIN (FORMAT BINARY)", ct))
        {
            var seen = new HashSet<int>();
            foreach (var (code, verses) in books)
            {
                var info = BibleBooks.FromCode(code)!;
                foreach (var v in verses)
                {
                    var id = BibleBooks.VerseId(info.BookId, v.Chapter, v.Verse);
                    if (!seen.Add(id)) continue; // a repeated verse number keeps its first text
                    await copy.StartRowAsync(ct);
                    await copy.WriteAsync(id, NpgsqlDbType.Integer, ct);
                    await copy.WriteAsync(info.BookId, NpgsqlDbType.Smallint, ct);
                    await copy.WriteAsync((short)v.Chapter, NpgsqlDbType.Smallint, ct);
                    await copy.WriteAsync((short)v.Verse, NpgsqlDbType.Smallint, ct);
                    await copy.WriteAsync(v.Text, NpgsqlDbType.Text, ct);
                    if (v.JesusText is null) await copy.WriteNullAsync(ct);
                    else await copy.WriteAsync(v.JesusText, NpgsqlDbType.Text, ct);
                    await copy.WriteAsync(JsonSerializer.Serialize(v.Segments, Json), NpgsqlDbType.Jsonb, ct);
                    total++;
                    if (v.JesusText is not null) jesus++;
                }
            }
            await copy.CompleteAsync(ct);
        }

        await conn.ExecuteAsync("""
            INSERT INTO Verses (VerseId, BookId, Chapter, Verse, Text, JesusText, Segments)
            SELECT VerseId, BookId, Chapter, Verse, Text, JesusText, Segments FROM VerseLoad
            ON CONFLICT (VerseId) DO UPDATE SET Text = EXCLUDED.Text, JesusText = EXCLUDED.JesusText, Segments = EXCLUDED.Segments
            """, transaction: tx, commandTimeout: 300);

        await tx.CommitAsync(ct);
        return new ImportResult(books.Count, total, jesus);
    }
}
