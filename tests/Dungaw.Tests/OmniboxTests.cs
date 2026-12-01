using Dungaw.Address;
using Dungaw.Store;

namespace Dungaw.Tests;

public class OmniboxTests
{
    static readonly SearchEngine Ddg = Omnibox.EngineById("duckduckgo");

    [Theory]
    [InlineData("example.com", "https://example.com")]
    [InlineData("  example.com/path?q=1  ", "https://example.com/path?q=1")]
    [InlineData("https://example.com", "https://example.com")]
    [InlineData("localhost:3000", "http://localhost:3000")]
    [InlineData("localhost", "http://localhost")]
    [InlineData("app.localhost:5173/x", "http://app.localhost:5173/x")]
    [InlineData("192.168.1.1", "http://192.168.1.1")]
    [InlineData("8.8.8.8", "https://8.8.8.8")]
    [InlineData("about:blank", "about:blank")]
    [InlineData("bbc.co.uk", "https://bbc.co.uk")]
    [InlineData("xn--bcher-kva.example", "https://xn--bcher-kva.example")]
    [InlineData("deno.land", "https://deno.land")]
    [InlineData("example.com:8080", "https://example.com:8080")]
    public void Addresses(string typed, string expected) =>
        Assert.Equal(expected, Omnibox.Resolve(typed, Ddg));

    [Theory]
    [InlineData("how to bake bread")]
    [InlineData("node.js")]
    [InlineData("readme.md")]
    [InlineData("3.5")]
    [InlineData("weather")]
    [InlineData("c#")]
    [InlineData("name@example.com")]
    public void Searches(string typed) =>
        Assert.Equal(Ddg.UrlFor(typed.Trim()), Omnibox.Resolve(typed, Ddg));

    [Fact]
    public void Empty_is_nothing() => Assert.Null(Omnibox.Resolve("   ", Ddg));

    [Fact]
    public void Search_words_are_escaped() =>
        Assert.Equal("https://duckduckgo.com/?q=a%26b%20c", Omnibox.Resolve("a&b c", Ddg));

    [Theory]
    [InlineData("https://example.com/", "https://example.com")]
    [InlineData("https://example.com/a/", "https://example.com/a/")]
    [InlineData("https://duckduckgo.com/?q=windows%20webview2", "https://duckduckgo.com/?q=windows webview2")]
    [InlineData("https://duckduckgo.com/?q=a%26b%20c", "https://duckduckgo.com/?q=a%26b c")]
    [InlineData("https://fr.wikipedia.org/wiki/%C3%89t%C3%A9", "https://fr.wikipedia.org/wiki/Été")]
    [InlineData("https://x.example/%2F%3F%23%25", "https://x.example/%2F%3F%23%25")]
    [InlineData("https://x.example/%E2%80%AEevil", "https://x.example/%E2%80%AEevil")]
    [InlineData("https://x.example/%ZZ%4", "https://x.example/%ZZ%4")]
    [InlineData("https://x.example/%FF", "https://x.example/%FF")]
    public void Display_is_readable_but_keeps_meaningful_escapes(string url, string shown) =>
        Assert.Equal(shown, Omnibox.Display(url));

    [Theory]
    [InlineData("https://github.com/jaysix06/dungaw/releases/tag/v1.0.0", "github.com")]
    [InlineData("https://www.example.com/a?b=c#d", "example.com")]
    [InlineData("https://docs.github.com/en", "docs.github.com")]
    [InlineData("http://localhost:5173/app", "localhost:5173")]
    [InlineData("https://example.com:443/", "example.com")]
    [InlineData("file:///C:/notes/a.txt", "file:///C:/notes/a.txt")]
    [InlineData("about:blank", "about:blank")]
    public void Minimal_shows_only_the_site(string url, string shown) =>
        Assert.Equal(shown, Omnibox.Minimal(url));

    [Fact]
    public void A_shown_address_submits_back_to_the_same_page()
    {
        var url = "https://duckduckgo.com/?q=a%26b%20c";
        Assert.Equal(url, Omnibox.Resolve(Omnibox.Display(url), Ddg));
    }
}

public class HistoryTests
{
    static readonly DateTime Now = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Address_prefix_beats_title_and_frequent_beats_rare()
    {
        var h = new History();
        h.Record("https://github.com/", "GitHub", Now);
        for (int i = 0; i < 5; i++) h.Record("https://www.gitlab.com/", "GitLab", Now);
        h.Record("https://example.com/blog", "Notes on git", Now);

        var s = h.Suggest("git", Now);
        Assert.Equal(new[] { "https://www.gitlab.com/", "https://github.com/", "https://example.com/blog" },
            s.Select(x => x.Url));
    }

    [Fact]
    public void Older_visits_count_for_less()
    {
        var h = new History();
        for (int i = 0; i < 4; i++) h.Record("https://news.example/old", "Old", Now.AddDays(-60));
        h.Record("https://news.example/new", "New", Now);
        Assert.Equal("https://news.example/new", h.Suggest("news", Now)[0].Url);
    }

    [Fact]
    public void Words_match_titles_in_any_order()
    {
        var h = new History();
        h.Record("https://a.example/p", "Baking sourdough bread at home", Now);
        Assert.Single(h.Suggest("bread sourdough", Now));
        Assert.Empty(h.Suggest("bread rye", Now));
    }

    [Fact]
    public void Only_web_pages_are_remembered()
    {
        var h = new History();
        h.Record("about:blank", null, Now);
        h.Record("edge://settings", null, Now);
        Assert.Empty(h.Visits);
    }
}
