using System.Text.RegularExpressions;

namespace ChristSays.Core.AppVersions;

/// <summary>What the app compares its own store version with to decide whether to ask people to update.</summary>
/// <param name="LatestVersion">Newer than this app: a dismissible "Update available" pop-up. Null: no pop-up.</param>
/// <param name="MinimumVersion">Newer than this app: a full-screen "Please update". Null: never.</param>
/// <param name="StoreUrl">Where the Update button goes. Null: the app works out its own store page.</param>
public sealed record PlatformVersion(string? LatestVersion, string? MinimumVersion, string? StoreUrl);

/// <summary>The answer of GET /api/v1/app-version. Same shape as Trope Shelf's.</summary>
public sealed record AppVersionInfo(PlatformVersion Ios, PlatformVersion Android)
{
    // One to four whole numbers with dots between, like 1, 1.2 or 1.2.0.
    private static readonly Regex VersionPattern = new(@"^\d{1,6}(\.\d{1,6}){0,3}$", RegexOptions.CultureInvariant);

    public static AppVersionInfo From(AppOptions o) => new(
        Platform(o.LatestIosVersion, o.MinimumIosVersion, o.IosStoreUrl),
        Platform(o.LatestAndroidVersion, o.MinimumAndroidVersion, o.AndroidStoreUrl));

    private static PlatformVersion Platform(string latestSetting, string minimumSetting, string storeUrlSetting)
    {
        var latest = Version(latestSetting);
        var minimum = Version(minimumSetting);
        // A minimum above the latest would send everyone to a store page that doesn't have it yet, so it counts as the latest.
        if (latest != null && minimum != null && Compare(minimum, latest) > 0) minimum = latest;
        return new PlatformVersion(latest, minimum, StoreUrl(storeUrlSetting));
    }

    /// <summary>
    /// The setting if it's a version, otherwise null. A typo turns the prompt off rather than sending everyone to a
    /// "Please update" screen they can't leave.
    /// </summary>
    public static string? Version(string? value)
    {
        var v = value?.Trim();
        if (string.IsNullOrEmpty(v)) return null;
        if (v.StartsWith('v') || v.StartsWith('V')) v = v[1..];
        return VersionPattern.IsMatch(v) ? v : null;
    }

    /// <summary>
    /// The setting if it's a link the phone can open in a store or browser, otherwise null. itms-beta is TestFlight's
    /// own link, for while the app is only on TestFlight.
    /// </summary>
    public static string? StoreUrl(string? value)
    {
        var v = value?.Trim();
        if (string.IsNullOrEmpty(v) || !Uri.TryCreate(v, UriKind.Absolute, out var uri)) return null;
        return uri.Scheme is "https" or "itms-apps" or "itms-beta" or "market" ? v : null;
    }

    /// <summary>Compares versions number by number, so 2.10 is newer than 2.9 and 2.1 is the same as 2.1.0.</summary>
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
}
