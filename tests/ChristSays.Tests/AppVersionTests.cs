using ChristSays.Core;
using ChristSays.Core.AppVersions;

namespace ChristSays.Tests;

public class AppVersionTests
{
    [Fact]
    public void Nothing_set_means_nothing_to_prompt()
    {
        var info = AppVersionInfo.From(new AppOptions());
        Assert.Equal(new PlatformVersion(null, null, null), info.Ios);
        Assert.Equal(new PlatformVersion(null, null, null), info.Android);
    }

    [Fact]
    public void Returns_each_platforms_versions_and_store_link()
    {
        var info = AppVersionInfo.From(new AppOptions
        {
            LatestIosVersion = "v2.2",
            MinimumIosVersion = " 2.0.1 ",
            IosStoreUrl = "https://apps.apple.com/app/id123",
            LatestAndroidVersion = "2.1",
        });
        Assert.Equal(new PlatformVersion("2.2", "2.0.1", "https://apps.apple.com/app/id123"), info.Ios);
        Assert.Equal(new PlatformVersion("2.1", null, null), info.Android);
    }

    [Fact]
    public void A_typo_is_ignored_rather_than_locking_people_out()
    {
        var ios = AppVersionInfo.From(new AppOptions { LatestIosVersion = "1.2.x", MinimumIosVersion = "two", IosStoreUrl = "javascript:alert(1)" }).Ios;
        Assert.Equal(new PlatformVersion(null, null, null), ios);
    }

    [Fact]
    public void Minimum_never_goes_above_latest() =>
        Assert.Equal("2.1", AppVersionInfo.From(new AppOptions { LatestIosVersion = "2.1", MinimumIosVersion = "3.0" }).Ios.MinimumVersion);

    [Fact]
    public void TestFlight_links_are_allowed() =>
        Assert.NotNull(AppVersionInfo.StoreUrl("itms-beta://beta.itunes.apple.com/v1/app/123"));

    [Theory]
    [InlineData("2.10", "2.9", 1)]
    [InlineData("2.1", "2.1.0", 0)]
    [InlineData("1.9.9", "2", -1)]
    public void Compares_number_by_number(string a, string b, int expected) =>
        Assert.Equal(expected, Math.Sign(AppVersionInfo.Compare(a, b)));
}
