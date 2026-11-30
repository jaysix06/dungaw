using Dungaw.Store;

namespace Dungaw.Tests;

public class BookmarkTests
{
    static readonly DateTime Now = new(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("https://Example.com/", "https://example.com")]
    [InlineData("https://example.com/a/b/#top", "https://example.com/a/b")]
    [InlineData("https://example.com/a?q=1", "https://example.com/a?q=1")]
    public void Addresses_are_compared_as_pages(string url, string normal) =>
        Assert.Equal(normal, Bookmarks.Normalize(url));

    [Fact]
    public void Toggle_adds_then_removes_the_same_page()
    {
        var b = new Bookmarks();
        Assert.True(b.Toggle("https://example.com/", "Example", Now));
        Assert.NotNull(b.Find("https://example.com"));
        Assert.False(b.Toggle("https://EXAMPLE.com", "Example", Now));
        Assert.Empty(b.All);
    }

    [Fact]
    public void Folders_rename_and_move()
    {
        var b = new Bookmarks();
        var x = b.Add("https://a.test/", "A", Now);
        b.Add("https://b.test/", "B", Now, "Reading");
        b.Move(x.Id, "work");
        b.Rename(x.Id, "  A page  ");
        Assert.Equal(new[] { "Reading", "work" }, b.Folders);
        Assert.Equal("A page", b.Find("https://a.test")!.Title);
    }

    [Fact]
    public void Search_and_suggest()
    {
        var b = new Bookmarks();
        b.Add("https://github.com/jaysix06/dungaw", "Dungaw on GitHub", Now);
        b.Add("https://news.example/", "Morning news", Now, "Daily");
        Assert.Single(b.Search("dungaw github"));
        Assert.Single(b.Search("daily"));
        Assert.Equal("https://github.com/jaysix06/dungaw", b.Suggest("github.com/jay")[0].Url);
        Assert.Equal("https://news.example/", b.Suggest("morning")[0].Url);
        Assert.Empty(b.Suggest("nothing here"));
    }

    [Fact]
    public void Changed_fires_and_empty_urls_are_dropped_on_load()
    {
        var b = new Bookmarks([new Bookmark { Url = "" }, new Bookmark { Url = "https://ok.test" }]);
        Assert.Single(b.All);
        int n = 0;
        b.Changed += () => n++;
        b.Add("https://x.test", "X", Now);
        b.Remove(b.All[0].Id);
        Assert.Equal(2, n);
    }
}
