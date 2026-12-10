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
    public void Remove_since_takes_only_pages_visited_from_then_on()
    {
        var h = new History();
        h.Record("https://example.com/old", "", Now.AddDays(-3));
        h.Record("https://example.com/edge", "", Now.AddHours(-2));
        h.Record("https://example.com/new", "", Now);
        int changes = 0;
        h.Changed += () => changes++;
        Assert.Equal(2, h.CountSince(Now.AddHours(-2)));
        Assert.Equal(2, h.RemoveSince(Now.AddHours(-2)));
        Assert.Equal(["https://example.com/old"], h.Visits.Select(v => v.Url));
        Assert.Equal(1, changes);
        Assert.Equal(0, h.RemoveSince(Now));
        Assert.Equal(1, changes);
    }

    [Fact]
    public void Periods_start_where_people_expect()
    {
        var wednesday = new DateTime(2026, 12, 2, 15, 30, 0, DateTimeKind.Local);
        DateTime Local(HistoryPeriod p, DayOfWeek first) => History.Since(p, wednesday, first).ToLocalTime();
        Assert.Equal(new DateTime(2026, 12, 2), Local(HistoryPeriod.Today, DayOfWeek.Monday));
        Assert.Equal(new DateTime(2026, 11, 30), Local(HistoryPeriod.Week, DayOfWeek.Monday));
        Assert.Equal(new DateTime(2026, 11, 29), Local(HistoryPeriod.Week, DayOfWeek.Sunday));
        Assert.Equal(new DateTime(2026, 12, 1), Local(HistoryPeriod.Month, DayOfWeek.Monday));
        Assert.Equal(DateTime.MinValue, History.Since(HistoryPeriod.All, wednesday, DayOfWeek.Monday));
        // On the week's first day, the week starts that morning.
        var monday = new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Local);
        Assert.Equal(new DateTime(2026, 11, 30), History.Since(HistoryPeriod.Week, monday, DayOfWeek.Monday).ToLocalTime());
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
