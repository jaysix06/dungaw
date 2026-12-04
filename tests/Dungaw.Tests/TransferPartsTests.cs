using System.Net;
using System.Net.Http.Headers;
using Dungaw.Store;
using Dungaw.Transfers;

namespace Dungaw.Tests;

public class ValidatorTests
{
    static HttpResponseMessage Reply(string? etag = null, DateTimeOffset? modified = null, DateTimeOffset? date = null)
    {
        var r = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent([]) };
        if (etag is not null) r.Headers.ETag = EntityTagHeaderValue.Parse(etag);
        if (modified is not null) r.Content.Headers.LastModified = modified;
        if (date is not null) r.Headers.Date = date;
        return r;
    }

    static readonly DateTimeOffset Noon = new(2026, 1, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_strong_etag_is_kept_and_a_weak_one_is_not()
    {
        Assert.Equal("\"abc\"", Validators.From(Reply("\"abc\"")).ETag);
        Assert.Null(Validators.From(Reply("W/\"abc\"")).ETag);
    }

    [Fact]
    public void Last_modified_is_kept_only_when_the_date_is_a_second_later()
    {
        Assert.Equal(Noon, Validators.From(Reply(modified: Noon, date: Noon.AddSeconds(1))).LastModified);
        Assert.Null(Validators.From(Reply(modified: Noon, date: Noon)).LastModified);
        Assert.Null(Validators.From(Reply(modified: Noon)).LastModified);
    }

    [Fact]
    public void If_range_prefers_the_etag()
    {
        var both = new Validators("\"v1\"", Noon);
        Assert.Equal("\"v1\"", both.IfRange()!.EntityTag!.Tag);
        Assert.Equal(Noon, new Validators(null, Noon).IfRange()!.Date);
        Assert.Null(Validators.None.IfRange());
    }

    [Fact]
    public void A_different_etag_or_date_means_another_version()
    {
        var mine = new Validators("\"v1\"", Noon);
        Assert.False(mine.ChangedIn(Reply("\"v1\"", Noon)));
        Assert.True(mine.ChangedIn(Reply("\"v2\"")));
        Assert.True(mine.ChangedIn(Reply(modified: Noon.AddDays(1))));
        Assert.False(mine.ChangedIn(Reply()));
    }
}

public class TokenBucketTests
{
    static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public void A_second_of_burst_goes_through_at_once()
    {
        var bucket = new TokenBucket(1000, S(0));
        Assert.Equal(TimeSpan.Zero, bucket.Take(1000, S(0)));
    }

    [Fact]
    public void Beyond_the_burst_the_reader_waits_for_its_debt()
    {
        var bucket = new TokenBucket(1000, S(0));
        bucket.Take(1000, S(0));
        Assert.Equal(S(0.5), bucket.Take(500, S(0)));
        // Half a second later the debt is paid, and nothing more is there.
        Assert.Equal(S(0.1), bucket.Take(100, S(0.5)));
    }

    [Fact]
    public void It_refills_but_never_past_one_second()
    {
        var bucket = new TokenBucket(1000, S(0));
        bucket.Take(1000, S(0));
        Assert.Equal(TimeSpan.Zero, bucket.Take(1000, S(10)));
        Assert.True(bucket.Take(1, S(10)) > TimeSpan.Zero);
    }

    [Fact]
    public void A_refund_pays_back_debt_but_saves_up_no_more_than_a_second()
    {
        var bucket = new TokenBucket(1000, S(0));
        Assert.Equal(S(0.5), bucket.Take(1500, S(0)));
        bucket.Refund(500, S(0));
        Assert.Equal(TimeSpan.Zero, bucket.Take(0, S(0)));
        bucket.Refund(5000, S(0));
        Assert.Equal(TimeSpan.Zero, bucket.Take(1000, S(0)));
        Assert.True(bucket.Take(1, S(0)) > TimeSpan.Zero);
    }

    [Fact]
    public void A_lower_rate_trims_what_is_saved_up()
    {
        var bucket = new TokenBucket(1000, S(0));
        bucket.SetRate(100, S(0));
        Assert.Equal(TimeSpan.Zero, bucket.Take(100, S(0)));
        Assert.Equal(S(1), bucket.Take(100, S(0)));
    }

    [Fact]
    public async Task Turning_the_limit_off_lets_a_waiting_reader_go()
    {
        var limiter = new RateLimiter();
        limiter.SetLimit(1000);
        await limiter.WaitAsync(1000, default);
        var waiting = limiter.WaitAsync(100_000, default).AsTask(); // 100 s of debt
        Assert.False(waiting.IsCompleted);
        limiter.SetLimit(null);
        await waiting.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Null(limiter.Limit);
    }
}

public class FileNamesTests
{
    [Fact]
    public void A_free_name_is_kept()
    {
        Assert.Equal(@"C:\d\a.zip", FileNames.Unique(@"C:\d\a.zip", _ => false));
    }

    [Fact]
    public void A_taken_name_gets_a_number()
    {
        var taken = new HashSet<string> { @"C:\d\a.zip", @"C:\d\a (1).zip" };
        Assert.Equal(@"C:\d\a (2).zip", FileNames.Unique(@"C:\d\a.zip", taken.Contains));
        Assert.Equal(@"C:\d\README (1)", FileNames.Unique(@"C:\d\README", p => p == @"C:\d\README"));
        Assert.Equal(@"C:\d\x.tar (1).gz", FileNames.Unique(@"C:\d\x.tar.gz", p => p == @"C:\d\x.tar.gz"));
    }
}

public class TakeoverRulesTests
{
    const long MB = 1024 * 1024;

    [Fact]
    public void Only_web_addresses_with_faster_downloads_on()
    {
        var prefs = new DownloadPrefs();
        Assert.True(TakeoverRules.MayTry(prefs, "https://example.com/a.zip", 0));
        Assert.True(TakeoverRules.MayTry(prefs, "http://example.com/a.zip", 5));
        Assert.False(TakeoverRules.MayTry(prefs, "blob:https://example.com/123", 0));
        Assert.False(TakeoverRules.MayTry(prefs, "data:text/plain,hi", 0));
        Assert.False(TakeoverRules.MayTry(prefs, "ftp://example.com/a.zip", 0));
        Assert.False(TakeoverRules.MayTry(new DownloadPrefs { Faster = false }, "https://example.com/a.zip", 0));
    }

    [Fact]
    public void Connections_go_from_1_to_32()
    {
        Assert.Equal(32, new DownloadPrefs { Connections = 32 }.ConnectionsNow);
        Assert.Equal(32, new DownloadPrefs { Connections = 99 }.ConnectionsNow);
        Assert.Equal(1, new DownloadPrefs { Connections = 0 }.ConnectionsNow);
        Assert.Equal(8, new DownloadPrefs().ConnectionsNow);
    }

    [Fact]
    public void Files_over_n_mb_leaves_small_known_files_to_the_browser()
    {
        var prefs = new DownloadPrefs { OnlyOver = true, OverMegabytes = 20 };
        Assert.False(TakeoverRules.MayTry(prefs, "https://example.com/a.zip", 20 * MB));
        Assert.True(TakeoverRules.MayTry(prefs, "https://example.com/a.zip", 20 * MB + 1));
        // Not known yet: the probe will tell.
        Assert.True(TakeoverRules.MayTry(prefs, "https://example.com/a.zip", 0));
        Assert.False(TakeoverRules.MayKeep(prefs, 3 * MB));
        Assert.True(TakeoverRules.MayKeep(prefs, 30 * MB));
        Assert.True(TakeoverRules.MayKeep(new DownloadPrefs(), 3));
    }
}
