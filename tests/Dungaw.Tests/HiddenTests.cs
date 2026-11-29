using Dungaw.Store;

namespace Dungaw.Tests;

public class HiddenTests
{
    static readonly DateTime Now = new(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Hidden_per_site_with_and_without_www()
    {
        var h = new HiddenElements();
        Assert.True(h.Add("www.example.com", "#cookie-banner", Now));
        Assert.Single(h.For("example.com"));
        Assert.Single(h.For("WWW.EXAMPLE.COM"));
        Assert.Empty(h.For("news.example.com"));
        Assert.Contains("#cookie-banner{display:none!important}", h.CssFor("example.com"));
    }

    [Fact]
    public void No_duplicates_and_removal()
    {
        var h = new HiddenElements();
        Assert.True(h.Add("a.test", ".promo", Now));
        Assert.False(h.Add("a.test", ".promo", Now));
        Assert.True(h.Remove("a.test", ".promo"));
        Assert.False(h.Remove("a.test", ".promo"));
        Assert.Empty(h.Snapshot());
    }

    [Theory]
    [InlineData("div{color:red}")]
    [InlineData(".a}body{display:none")]
    [InlineData("x;y")]
    [InlineData("a/*b")]
    [InlineData("  ")]
    public void Unsafe_selectors_are_refused(string selector) =>
        Assert.False(new HiddenElements().Add("a.test", selector, Now));

    [Fact]
    public void Unsafe_entries_in_the_file_are_dropped_on_load()
    {
        var file = new Dictionary<string, List<HiddenEntry>>
        {
            ["a.test"] = [new() { Selector = ".ok" }, new() { Selector = "x}y{z" }],
        };
        var h = new HiddenElements(file);
        Assert.Equal(new[] { ".ok" }, h.For("a.test").Select(e => e.Selector));
    }

    [Fact]
    public void Changed_fires_on_add_and_remove()
    {
        var h = new HiddenElements();
        int n = 0;
        h.Changed += () => n++;
        h.Add("a.test", ".x", Now);
        h.Remove("a.test", ".x");
        Assert.Equal(2, n);
    }
}
