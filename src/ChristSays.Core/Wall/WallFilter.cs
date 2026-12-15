using System.Text.RegularExpressions;

namespace ChristSays.Core.Wall;

/// <summary>
/// A first check on what people post to the prayer wall, before anyone sees it: no links or phone numbers
/// (the usual way spam gets in) and no swearing. Reports and blocks handle the rest. Add words to
/// <see cref="Words"/> as they come up.
/// </summary>
public static partial class WallFilter
{
    internal static readonly HashSet<string> Words = new(StringComparer.OrdinalIgnoreCase)
    {
        "fuck", "fucking", "fucker", "motherfucker", "shit", "bullshit", "bitch", "cunt", "asshole", "dickhead",
        "pussy", "whore", "slut", "bastard", "retard", "porn", "nude", "nudes", "onlyfans",
    };

    /// <summary>Null when the text can go up; otherwise a message to show the person.</summary>
    public static string? Problem(string text)
    {
        if (LinkPattern().IsMatch(text)) return "Links can't be posted on the prayer wall.";
        if (PhonePattern().IsMatch(text)) return "Phone numbers can't be posted on the prayer wall.";
        foreach (Match m in WordPattern().Matches(text))
            if (Words.Contains(m.Value)) return "Please keep the prayer wall free of language like that.";
        return null;
    }

    [GeneratedRegex(@"https?://|www\.|\b[a-z0-9-]+\.(com|net|org|io|co|me|ly|gg|app|xyz|info|biz)\b", RegexOptions.IgnoreCase)]
    private static partial Regex LinkPattern();

    [GeneratedRegex(@"(\+?\d[\s().-]?){10,}")]
    private static partial Regex PhonePattern();

    [GeneratedRegex(@"[A-Za-z]+")]
    private static partial Regex WordPattern();
}
