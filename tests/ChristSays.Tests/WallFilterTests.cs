using ChristSays.Core.Wall;

namespace ChristSays.Tests;

public class WallFilterTests
{
    [Theory]
    [InlineData("Please pray for my mom's surgery on Friday.")]
    [InlineData("Pray for peace in our home. Shitake mushrooms are not a prayer request, but this is.")]
    [InlineData("Praying for strength after losing my job at 3.5 years in.")]
    public void Lets_ordinary_prayers_through(string text) => Assert.Null(WallFilter.Problem(text));

    [Theory]
    [InlineData("Check out https://example.com")]
    [InlineData("go to www.example.com")]
    [InlineData("visit mysite.com today")]
    public void Stops_links(string text) => Assert.Contains("Links", WallFilter.Problem(text));

    [Fact]
    public void Stops_phone_numbers() => Assert.Contains("Phone", WallFilter.Problem("Call me at (555) 123-4567"));

    [Fact]
    public void Stops_swearing_whatever_the_case() => Assert.NotNull(WallFilter.Problem("This is BULLSHIT"));

    [Fact]
    public void Clean_trims_and_closes_up_blank_lines() =>
        Assert.Equal("Pray for us.\n\nThank you", WallService.Clean("  Pray for us.\r\n\r\n\r\n\r\nThank you  "));
}
