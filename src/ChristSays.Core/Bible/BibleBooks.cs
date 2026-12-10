namespace ChristSays.Core.Bible;

public sealed record BookInfo(short BookId, string Code, string Name, string Slug, string Testament);

/// <summary>The 66 books of the Protestant canon, in order, with their USFM codes.</summary>
public static class BibleBooks
{
    public static readonly IReadOnlyList<BookInfo> All = Build(
    [
        ("GEN", "Genesis"), ("EXO", "Exodus"), ("LEV", "Leviticus"), ("NUM", "Numbers"), ("DEU", "Deuteronomy"),
        ("JOS", "Joshua"), ("JDG", "Judges"), ("RUT", "Ruth"), ("1SA", "1 Samuel"), ("2SA", "2 Samuel"),
        ("1KI", "1 Kings"), ("2KI", "2 Kings"), ("1CH", "1 Chronicles"), ("2CH", "2 Chronicles"), ("EZR", "Ezra"),
        ("NEH", "Nehemiah"), ("EST", "Esther"), ("JOB", "Job"), ("PSA", "Psalms"), ("PRO", "Proverbs"),
        ("ECC", "Ecclesiastes"), ("SNG", "Song of Songs"), ("ISA", "Isaiah"), ("JER", "Jeremiah"), ("LAM", "Lamentations"),
        ("EZK", "Ezekiel"), ("DAN", "Daniel"), ("HOS", "Hosea"), ("JOL", "Joel"), ("AMO", "Amos"),
        ("OBA", "Obadiah"), ("JON", "Jonah"), ("MIC", "Micah"), ("NAM", "Nahum"), ("HAB", "Habakkuk"),
        ("ZEP", "Zephaniah"), ("HAG", "Haggai"), ("ZEC", "Zechariah"), ("MAL", "Malachi"),
        ("MAT", "Matthew"), ("MRK", "Mark"), ("LUK", "Luke"), ("JHN", "John"), ("ACT", "Acts"),
        ("ROM", "Romans"), ("1CO", "1 Corinthians"), ("2CO", "2 Corinthians"), ("GAL", "Galatians"), ("EPH", "Ephesians"),
        ("PHP", "Philippians"), ("COL", "Colossians"), ("1TH", "1 Thessalonians"), ("2TH", "2 Thessalonians"), ("1TI", "1 Timothy"),
        ("2TI", "2 Timothy"), ("TIT", "Titus"), ("PHM", "Philemon"), ("HEB", "Hebrews"), ("JAS", "James"),
        ("1PE", "1 Peter"), ("2PE", "2 Peter"), ("1JN", "1 John"), ("2JN", "2 John"), ("3JN", "3 John"),
        ("JUD", "Jude"), ("REV", "Revelation"),
    ]);

    /// <summary>The four Gospels, where nearly all of Jesus's words are.</summary>
    public static readonly IReadOnlyList<string> Gospels = ["MAT", "MRK", "LUK", "JHN"];

    private static readonly Dictionary<string, BookInfo> ByCode = All.ToDictionary(b => b.Code, StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, BookInfo> BySlug = All.ToDictionary(b => b.Slug, StringComparer.OrdinalIgnoreCase);

    public static BookInfo? FromCode(string code) => ByCode.GetValueOrDefault(code.Trim());
    public static BookInfo? FromSlug(string slug) => BySlug.GetValueOrDefault(slug.Trim());
    public static BookInfo FromId(int bookId) => All[bookId - 1];

    public static int VerseId(int bookId, int chapter, int verse) => bookId * 1_000_000 + chapter * 1000 + verse;

    public static (int BookId, int Chapter, int Verse) Split(int verseId) =>
        (verseId / 1_000_000, verseId / 1000 % 1000, verseId % 1000);

    private static List<BookInfo> Build((string Code, string Name)[] books) =>
        books.Select((b, i) => new BookInfo(
            (short)(i + 1), b.Code, b.Name, b.Name.ToLowerInvariant().Replace(' ', '-'), i < 39 ? "OT" : "NT")).ToList();
}
