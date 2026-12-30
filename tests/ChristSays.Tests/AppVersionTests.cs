using ChristSays.Core;
using ChristSays.Core.AppVersion;
using ChristSays.Core.Common;

namespace ChristSays.Tests;

public class AppVersionTests
{
    private static AppVersionOptions Options(string latest = "", string minimum = "", string store = "") =>
        new() { Ios = new() { Latest = latest, Minimum = minimum, StoreUrl = store } };

    [Fact]
    public void Nothing_set_means_nothing_to_prompt()
    {
        var info = AppVersionService.For(new AppVersionOptions(), "android");
        Assert.Equal(new AppVersionInfo("android", null, null, null), info);
    }

    [Fact]
    public void Returns_the_set_versions_and_store_link()
    {
        var info = AppVersionService.For(Options("v2.2", "2.0.1", "https://apps.apple.com/app/id123"), "iOS");
        Assert.Equal(new AppVersionInfo("ios", "2.2", "2.0.1", "https://apps.apple.com/app/id123"), info);
    }

    [Fact]
    public void A_typo_is_ignored_rather_than_locking_people_out()
    {
        var info = AppVersionService.For(Options("2.2 beta", "two", "javascript:alert(1)"), "ios");
        Assert.Null(info.LatestVersion);
        Assert.Null(info.MinimumVersion);
        Assert.Null(info.StoreUrl);
    }

    [Fact]
    public void Minimum_never_goes_above_latest() =>
        Assert.Equal("2.1", AppVersionService.For(Options("2.1", "3.0"), "ios").MinimumVersion);

    [Theory]
    [InlineData("2.10", "2.9", 1)]
    [InlineData("2.1", "2.1.0", 0)]
    [InlineData("1.9.9", "2", -1)]
    public void Compares_number_by_number(string a, string b, int expected) =>
        Assert.Equal(expected, Math.Sign(AppVersionService.Compare(a, b)));

    [Fact]
    public void Unknown_platform_is_a_bad_request() =>
        Assert.Equal(400, Assert.Throws<AppException>(() => AppVersionService.For(new AppVersionOptions(), "windows")).Status);
}
