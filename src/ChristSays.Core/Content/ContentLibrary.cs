using System.Text.Json;
using System.Text.RegularExpressions;
using ChristSays.Core.Bible;

namespace ChristSays.Core.Content;

/// <summary>A passage reference like "MAT 11:28-30": book code, chapter, first and last verse.</summary>
public sealed record VerseRef(string BookCode, int Chapter, int StartVerse, int EndVerse)
{
    public int StartId => BibleBooks.VerseId(BibleBooks.FromCode(BookCode)!.BookId, Chapter, StartVerse);
    public int EndId => BibleBooks.VerseId(BibleBooks.FromCode(BookCode)!.BookId, Chapter, EndVerse);

    public static VerseRef Parse(string value)
    {
        var m = RefPattern.Pattern().Match(value.Trim());
        if (!m.Success || BibleBooks.FromCode(m.Groups[1].Value) is null)
            throw new FormatException($"\"{value}\" isn't a reference like \"MAT 11:28-30\".");
        var start = int.Parse(m.Groups[3].Value);
        var end = m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : start;
        if (end < start) throw new FormatException($"\"{value}\" ends before it starts.");
        return new VerseRef(m.Groups[1].Value.ToUpperInvariant(), int.Parse(m.Groups[2].Value), start, end);
    }
}

internal static partial class RefPattern
{
    [GeneratedRegex(@"^([1-3A-Za-z]{3})\s+(\d+):(\d+)(?:-(\d+))?$")]
    public static partial Regex Pattern();
}

public sealed record DailySaying(string Ref, string Title, string Reflection, string Prayer)
{
    public VerseRef Reference => VerseRef.Parse(Ref);
}

public sealed record Topic(string Slug, string Name, string Icon, string Heading, string[] Keywords, string[] SearchTerms, string[] Passages)
{
    public IReadOnlyList<VerseRef> References => Passages.Select(VerseRef.Parse).ToList();
}

/// <summary>The hand-written content that ships with the API: the daily sayings and the Ask the Gospels topics.</summary>
public static class ContentLibrary
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public static readonly IReadOnlyList<DailySaying> Sayings = Load<List<DailySaying>>("daily-sayings.json");
    public static readonly IReadOnlyList<Topic> Topics = Load<List<Topic>>("topics.json");

    private static T Load<T>(string file)
    {
        var asm = typeof(ContentLibrary).Assembly;
        var name = asm.GetManifestResourceNames().Single(n => n.EndsWith(".Content." + file, StringComparison.Ordinal));
        using var stream = asm.GetManifestResourceStream(name)!;
        return JsonSerializer.Deserialize<T>(stream, Json)!;
    }
}
