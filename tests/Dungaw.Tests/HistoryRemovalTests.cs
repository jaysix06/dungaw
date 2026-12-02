using System.Globalization;
using Dungaw.Store;

namespace Dungaw.Tests;

public class HistoryRemovalTests
{
    static readonly DateTime Now = new(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Remove_takes_one_page_and_leaves_the_rest()
    {
        var h = new History();
        h.Record("https://example.com/a", "A", Now);
        h.Record("https://example.com/b", "B", Now);
        h.Remove("https://example.com/a");
        Assert.Equal(["https://example.com/b"], h.Visits.Select(v => v.Url));
    }

    [Fact]
    public void Remove_site_takes_every_page_of_the_site_only()
    {
        var h = new History();
        h.Record("https://news.example.com/a", "", Now);
        h.Record("https://www.example.com/b", "", Now);
        h.Record("https://example.org/c", "", Now);
        int changes = 0;
        h.Changed += () => changes++;
        Assert.Equal(2, h.RemoveSite("example.com"));
        Assert.Equal(["https://example.org/c"], h.Visits.Select(v => v.Url));
        Assert.Equal(1, changes);
        Assert.Equal(0, h.RemoveSite("nothing.test"));
        Assert.Equal(1, changes);
    }

    [Fact]
    public void Removed_pages_leave_the_suggestions()
    {
        var h = new History();
        h.Record("https://example.com/", "Example", Now);
        h.RemoveSite("example.com");
        Assert.Empty(h.Suggest("exa", Now));
    }

    [Fact]
    public void Days_read_as_people_say_them()
    {
        var saved = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-GB");
        try
        {
            var today = new DateTime(2026, 12, 2); // a Wednesday
            Assert.Equal("Today", Words.Day(today.AddHours(9), today));
            Assert.Equal("Yesterday", Words.Day(today.AddDays(-1), today));
            Assert.Equal("Friday", Words.Day(today.AddDays(-5), today));
            Assert.Equal("Monday, 23 November", Words.Day(today.AddDays(-9), today));
            Assert.Equal("24 December 2025", Words.Day(new DateTime(2025, 12, 24), today));
        }
        finally { CultureInfo.CurrentCulture = saved; }
    }
}
