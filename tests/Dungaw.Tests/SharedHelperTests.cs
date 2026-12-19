using Dungaw.Shield;
using Dungaw.Store;

namespace Dungaw.Tests;

/// The small helpers several parts of the app share.
public class SharedHelperTests
{
    [Theory]
    [InlineData("www.example.com", "example.com")]
    [InlineData("WWW.Example.com", "Example.com")]
    [InlineData("example.com", "example.com")]
    [InlineData("www.", "www.")]
    [InlineData("wwwexample.com", "wwwexample.com")]
    public void WithoutWww_drops_only_a_leading_www(string host, string expected) =>
        Assert.Equal(expected, Domains.WithoutWww(host));

    [Theory]
    [InlineData("www.facebook.com", true)]
    [InlineData("web.facebook.com", true)]
    [InlineData("www.messenger.com", true)]
    [InlineData("web.whatsapp.com", true)]
    [InlineData("whatsapp.com", false)]
    [InlineData("Mail.Google.com", true)]
    [InlineData("www.google.com", false)]
    [InlineData("notfacebook.com", false)]
    [InlineData("", false)]
    public void IsLiveSite_knows_chat_and_mail(string host, bool live) =>
        Assert.Equal(live, Domains.IsLiveSite(host));

    [Theory]
    [InlineData("https://example.com/", true, true)]
    [InlineData("HTTP://example.com/", true, false)]
    [InlineData("file:///C:/a.html", false, false)]
    [InlineData("edge://settings", false, false)]
    [InlineData("", false, false)]
    public void IsWeb_and_IsHttps(string url, bool web, bool https)
    {
        Assert.Equal(web, Domains.IsWeb(url));
        Assert.Equal(https, Domains.IsHttps(url));
    }

    [Fact]
    public void Count_says_one_or_many()
    {
        Assert.Equal("1 page", Words.Count(1, "page"));
        Assert.Equal("0 pages", Words.Count(0, "page"));
        Assert.Equal("3 bookmarks", Words.Count(3, "bookmark"));
    }

    [Fact]
    public void Ago_rounds_to_the_largest_unit()
    {
        var now = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal("just now", Words.Ago(now.AddSeconds(-30), now));
        Assert.Equal("5 minutes ago", Words.Ago(now.AddMinutes(-5), now));
        Assert.Equal("1 hour ago", Words.Ago(now.AddMinutes(-90), now));
        Assert.Equal("3 days ago", Words.Ago(now.AddDays(-3), now));
    }

    [Theory]
    [InlineData("env_chromium", true)]
    [InlineData("env_edge", true)]
    [InlineData("env_firefox", false)]
    [InlineData("!env_firefox", true)]
    [InlineData("env_firefox || env_chromium", true)]
    [InlineData("(env_chromium && !env_safari) || env_mobile", true)]
    [InlineData("env_chromium && env_mobile", false)]
    [InlineData("env_chromium &&", false)]
    public void Filter_conditions_read_as_uBlock_on_Edge(string condition, bool holds) =>
        Assert.Equal(holds, FilterConditions.Holds(condition));

    [Theory]
    [InlineData("none", WallKind.None, "")]
    [InlineData("builtin:lake", WallKind.Photo, "lake")]
    [InlineData("color:#1F2A44", WallKind.Colour, "#1F2A44")]
    [InlineData("gradient:#000000,#FFFFFF", WallKind.Gradient, "#000000,#FFFFFF")]
    [InlineData(@"picture:C:\Pictures\a.jpg", WallKind.Picture, @"C:\Pictures\a.jpg")]
    public void Wall_sources_have_a_kind_and_an_argument(string source, WallKind kind, string argument)
    {
        Assert.Equal(kind, WallPrefs.KindOf(source));
        Assert.Equal(argument, WallPrefs.ArgumentOf(source));
    }

    [Fact]
    public void A_retired_picture_shows_as_the_one_nearest_it()
    {
        Assert.Equal("mountain", new WallPrefs { Source = "builtin:lake" }.Photo?.Id);
        Assert.Equal("great-wave", new WallPrefs { Source = "builtin:waves" }.Photo?.Id);
        Assert.Equal("autumn-run", new WallPrefs { Source = "builtin:hills" }.Photo?.Id);
        Assert.Null(new WallPrefs { Source = "color:#000000" }.Photo);
    }

    [Fact]
    public void Every_ground_has_a_description()
    {
        foreach (var (id, _, about) in LookPrefs.Grounds)
        {
            Assert.False(string.IsNullOrWhiteSpace(about));
            Assert.Equal(about, new LookPrefs { Ground = id }.GroundAbout);
        }
    }

    [Fact]
    public void Hidden_elements_and_filters_write_the_same_rule() =>
        Assert.Equal("#a{display:none!important}\n", CosmeticFilters.Css(["#a"]));
}
