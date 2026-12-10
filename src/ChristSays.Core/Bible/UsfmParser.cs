using System.Text;
using System.Text.RegularExpressions;

namespace ChristSays.Core.Bible;

/// <summary>A run of verse text; J is true for the words of Jesus (red letters).</summary>
public sealed record Segment(string T, bool J);

public sealed record ParsedVerse(string BookCode, int Chapter, int Verse, string Text, string? JesusText, IReadOnlyList<Segment> Segments);

/// <summary>
/// Reads one book of a USFM Bible (the format eBible.org publishes the World English Bible in) into verses.
/// Keeps the verse text, drops footnotes, cross references and headings, and splits each verse into runs so
/// the words of Jesus, marked \wj ... \wj*, can be shown in red and searched on their own.
/// </summary>
public static partial class UsfmParser
{
    public static string? BookCode(string usfm)
    {
        var m = IdLine().Match(usfm);
        return m.Success ? m.Groups[1].Value.ToUpperInvariant() : null;
    }

    public static IReadOnlyList<ParsedVerse> Parse(string usfm)
    {
        var code = BookCode(usfm) ?? throw new FormatException("The USFM file has no \\id line.");

        // 1. Notes and pictures are not part of the verse text.
        var text = Notes().Replace(usfm, " ");
        // 2. Word-level markup keeps the word and drops its attributes: \w grace|strong="G5485"\w* -> grace
        text = WordMarkup().Replace(text, "$1");
        // 3. Headings, titles and other whole-line markers aren't verse text.
        text = HeadingLines().Replace(text, "");

        var verses = new List<ParsedVerse>();
        var chapter = 0;
        var verse = 0;
        var redLetter = false;
        var runs = new List<Segment>();
        var current = new StringBuilder();

        void EndRun()
        {
            if (current.Length > 0) runs.Add(new Segment(current.ToString(), redLetter));
            current.Clear();
        }

        void EndVerse()
        {
            EndRun();
            if (chapter > 0 && verse > 0)
            {
                var v = Build(code, chapter, verse, runs);
                if (v is not null) verses.Add(v);
            }
            runs = [];
            verse = 0;
        }

        var pos = 0;
        foreach (Match m in Marker().Matches(text))
        {
            if (m.Index < pos) continue; // already consumed as a chapter or verse number
            if (verse > 0) current.Append(text, pos, m.Index - pos);
            pos = m.Index + m.Length;

            var name = m.Groups[1].Value;
            var closing = m.Groups[2].Value == "*";
            switch (name)
            {
                case "c":
                {
                    EndVerse();
                    var n = Number().Match(text, pos);
                    if (n.Success && n.Index == SkipSpaces(text, pos))
                    {
                        chapter = int.Parse(n.Groups[1].Value);
                        pos = n.Index + n.Length;
                    }
                    redLetter = false;
                    break;
                }
                case "v":
                {
                    var keepRed = redLetter;
                    EndVerse();
                    redLetter = keepRed; // \wj can run on across a verse number
                    var n = Number().Match(text, pos);
                    if (n.Success && n.Index == SkipSpaces(text, pos))
                    {
                        verse = int.Parse(n.Groups[1].Value);
                        pos = n.Index + n.Length;
                    }
                    break;
                }
                case "wj":
                    EndRun();
                    redLetter = !closing;
                    break;
                default:
                    // Paragraph and poetry markers start a new line of text: keep a space between words.
                    if (!closing && ParagraphMarkers.Contains(name)) current.Append(' ');
                    break;
            }
        }
        if (verse > 0) current.Append(text, pos, text.Length - pos);
        EndVerse();
        return verses;
    }

    private static int SkipSpaces(string s, int i)
    {
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        return i;
    }

    private static ParsedVerse? Build(string code, int chapter, int verse, List<Segment> raw)
    {
        // Collapse white space and merge neighbouring runs of the same colour. A run that is only a space
        // carries no colour, so it joins the run before it.
        var merged = new List<Segment>();
        foreach (var r in raw)
        {
            var t = Spaces().Replace(r.T, " ");
            if (t.Length == 0) continue;
            var red = t.Trim().Length == 0 && merged.Count > 0 ? merged[^1].J : r.J;
            if (merged.Count > 0 && merged[^1].T.EndsWith(' ') && t.StartsWith(' ')) t = t[1..];
            if (t.Length == 0) continue;
            if (merged.Count > 0 && merged[^1].J == red) merged[^1] = merged[^1] with { T = merged[^1].T + t };
            else merged.Add(new Segment(t, red));
        }
        if (merged.Count == 0) return null;
        merged[0] = merged[0] with { T = merged[0].T.TrimStart() };
        merged[^1] = merged[^1] with { T = merged[^1].T.TrimEnd() };
        merged.RemoveAll(s => s.T.Length == 0);
        if (merged.Count == 0) return null;

        var text = string.Concat(merged.Select(s => s.T));
        var jesus = string.Join(" ", merged.Where(s => s.J).Select(s => s.T.Trim())).Trim();
        // Quote marks or an ellipsis alone aren't words of Jesus: show the whole verse in black.
        if (!jesus.Any(char.IsLetterOrDigit)) return new ParsedVerse(code, chapter, verse, text, null, [new Segment(text, false)]);
        return new ParsedVerse(code, chapter, verse, text, jesus, merged);
    }

    private static readonly HashSet<string> ParagraphMarkers =
    [
        "p", "m", "po", "pr", "cls", "pmo", "pm", "pmc", "pmr", "pi", "pi1", "pi2", "pi3", "mi", "nb", "pc", "ph", "ph1", "ph2",
        "b", "q", "q1", "q2", "q3", "q4", "qr", "qc", "qa", "qm", "qm1", "qm2", "li", "li1", "li2", "li3", "lim", "d", "sp",
    ];

    [GeneratedRegex(@"^\\id\s+([A-Za-z0-9]{3})", RegexOptions.Multiline)]
    private static partial Regex IdLine();

    [GeneratedRegex(@"\\(f|fe|ef|x|ex|fig)\s.*?\\\1\*", RegexOptions.Singleline)]
    private static partial Regex Notes();

    [GeneratedRegex(@"\\\+?w\s+(.*?)(?:\|[^\\]*)?\\\+?w\*", RegexOptions.Singleline)]
    private static partial Regex WordMarkup();

    [GeneratedRegex(@"^\\(?:id|ide|h|toc\d?|toca\d?|mt\d?|mte\d?|ms\d?|mr|s\d?|sr|r|rem|sts|cl|cp|ca|va|vp|usfm|restore|imt\d?|is\d?|ip|ipi|im|imi|iot|io\d?|ie)\b.*$", RegexOptions.Multiline)]
    private static partial Regex HeadingLines();

    [GeneratedRegex(@"\\\+?([a-z]+\d*)(\*?)")]
    private static partial Regex Marker();

    [GeneratedRegex(@"(\d+)(?:-\d+)?[a-z]?")]
    private static partial Regex Number();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
