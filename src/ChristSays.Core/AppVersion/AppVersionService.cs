using System.Text.RegularExpressions;
using ChristSays.Core.Common;

namespace ChristSays.Core.AppVersion;

/// <summary>
/// What the app needs to decide whether to ask people to update: the newest version in the store, the oldest
/// version that still works, and where to send them. Each value is null when it isn't set (or isn't valid),
/// and the app shows nothing for a null.
/// </summary>
public sealed record AppVersionInfo(string Platform, string? LatestVersion, string? MinimumVersion, string? StoreUrl);

public static partial class AppVersionService
{
    public static AppVersionInfo For(AppVersionOptions options, string? platform)
    {
        var p = (platform ?? "").Trim().ToLowerInvariant();
        var settings = p switch
        {
            "ios" => options.Ios,
            "android" => options.Android,
            _ => throw AppException.BadRequest("bad_platform", "Send platform=ios or platform=android."),
        };
        var latest = CleanVersion(settings.Latest);
        var minimum = CleanVersion(settings.Minimum);
        // A minimum above the latest would lock everyone out with nothing to update to, so it's treated as the latest.
        if (latest != null && minimum != null && Compare(minimum, latest) > 0) minimum = latest;
        return new AppVersionInfo(p, latest, minimum, CleanStoreUrl(settings.StoreUrl));
    }

    /// <summary>"2.1", "2.1.0" or "v2.1.3" become a plain dotted version; anything else (a typo) is null so no prompt shows.</summary>
    public static string? CleanVersion(string? value)
    {
        var v = (value ?? "").Trim();
        if (v.StartsWith('v') || v.StartsWith('V')) v = v[1..];
        return VersionPattern().IsMatch(v) ? v : null;
    }

    /// <summary>Only store links: https pages, and the App Store, TestFlight and Play Store app links.</summary>
    public static string? CleanStoreUrl(string? value)
    {
        var v = (value ?? "").Trim();
        if (!Uri.TryCreate(v, UriKind.Absolute, out var uri)) return null;
        return uri.Scheme is "https" or "itms-apps" or "itms-beta" or "market" ? v : null;
    }

    /// <summary>Compares dotted versions number by number, so 2.10 is newer than 2.9 and 2.1 equals 2.1.0.</summary>
    public static int Compare(string a, string b)
    {
        var x = a.Split('.').Select(int.Parse).ToArray();
        var y = b.Split('.').Select(int.Parse).ToArray();
        for (var i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            var c = (i < x.Length ? x[i] : 0).CompareTo(i < y.Length ? y[i] : 0);
            if (c != 0) return c;
        }
        return 0;
    }

    [GeneratedRegex(@"^\d{1,6}(\.\d{1,6}){0,3}$")]
    private static partial Regex VersionPattern();
}
