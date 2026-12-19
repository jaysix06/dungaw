using System.Text.Json.Nodes;
using Dungaw.Shield;

namespace Dungaw.Tests;

public class YouTubeRulesTests
{
    static string BundledText()
    {
        var dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "filters", "youtube.json"))) dir = Path.GetDirectoryName(dir)!;
        return File.ReadAllText(Path.Combine(dir, "filters", "youtube.json"));
    }

    /// The built-in rules with one part changed.
    static string With(string key, JsonNode? value)
    {
        var json = JsonNode.Parse(BundledText())!.AsObject();
        if (value is null) json.Remove(key); else json[key] = value;
        return json.ToJsonString();
    }

    [Fact]
    public void The_built_in_rules_pass_and_hold_what_the_app_had()
    {
        var rules = YouTubeRules.Bundled;
        Assert.Contains("www.youtube.com", rules.Hosts);
        Assert.Contains("youtube-nocookie.com", rules.Hosts);
        Assert.Equal(["adPlacements", "adSlots", "playerAds", "adBreakHeartbeatParams"], rules.AdKeys);
        Assert.Equal(["streamingData", "videoDetails", "playabilityStatus"], rules.PlayerMarkers);
        Assert.Equal(["ad-showing", "ad-interrupting"], rules.AdShowing);
        Assert.Contains(".ytp-skip-ad-button", rules.SkipButtons);
        Assert.Contains("#masthead-ad", rules.Hide);
        Assert.True(rules.IsYouTube("m.youtube.com"));
        Assert.False(rules.IsYouTube("example.com"));
        // One rule per selector, so a selector the engine doesn't know drops only its own.
        Assert.Equal(rules.Hide.Length, rules.HideCss().Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Equal(rules.Hide, YouTubeRules.Parse(BundledText())!.Hide);
    }

    [Theory]
    [InlineData("example.com")]
    [InlineData("youtube.com.evil.test")]
    [InlineData("notyoutube.com")]
    [InlineData("WWW.YOUTUBE.COM")]
    [InlineData(".youtube.com")]
    [InlineData("")]
    public void Hosts_must_be_youtubes_own(string host) =>
        Assert.Null(YouTubeRules.Parse(With("hosts", new JsonArray("www.youtube.com", host))));

    [Theory]
    [InlineData("adPlacements'];alert(1);//")]
    [InlineData("constructor()")]
    [InlineData("a b")]
    [InlineData("1abc")]
    [InlineData("")]
    public void Keys_must_be_plain_names(string key) =>
        Assert.Null(YouTubeRules.Parse(With("adKeys", new JsonArray("adSlots", key))));

    [Theory]
    [InlineData("a } body { display: none")]
    [InlineData("a { }")]
    [InlineData("a /* swallow the rest")]
    [InlineData("@import url(https://evil.test/x.css)")]
    [InlineData("a\\7b")]
    [InlineData("a; b")]
    [InlineData("   ")]
    public void Selectors_cant_reach_past_themselves(string selector)
    {
        Assert.Null(YouTubeRules.Parse(With("hide", new JsonArray("#masthead-ad", selector))));
        Assert.Null(YouTubeRules.Parse(With("skipButtons", new JsonArray(selector))));
        Assert.Null(YouTubeRules.Parse(With("player", selector)));
    }

    [Fact]
    public void Sizes_are_capped()
    {
        Assert.Null(YouTubeRules.Parse(With("hide", new JsonArray([.. Enumerable.Range(0, 201).Select(i => (JsonNode?)$"#ad{i}")]))));
        Assert.Null(YouTubeRules.Parse(With("hide", new JsonArray(new string('a', 301)))));
        Assert.Null(YouTubeRules.Parse(With("adKeys", new JsonArray(new string('a', 65)))));
        Assert.Null(YouTubeRules.Parse(With("about", new string(' ', YouTubeRules.MostBytes))));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"format\": 1}")]
    [InlineData("<!doctype html><html>404</html>")]
    public void Broken_text_is_refused(string text) => Assert.Null(YouTubeRules.Parse(text));

    [Fact]
    public void A_missing_part_or_a_newer_format_is_refused()
    {
        Assert.Null(YouTubeRules.Parse(With("format", 2)));
        Assert.Null(YouTubeRules.Parse(With("hosts", null)));
        Assert.Null(YouTubeRules.Parse(With("adKeys", new JsonArray())));
        Assert.Null(YouTubeRules.Parse(With("player", null)));
        Assert.Null(YouTubeRules.Parse(With("hide", new JsonArray(1, 2))));
        // Parts it doesn't know are left alone, so a later file can add some.
        Assert.NotNull(YouTubeRules.Parse(With("somethingNew", "x")));
        Assert.NotNull(YouTubeRules.Parse(With("hide", null)));
    }

    sealed class Site(Func<string?> text) : HttpMessageHandler
    {
        public int Asked;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Asked++;
            Assert.Equal(FilterLists.YouTubeRulesUrl, request.RequestUri!.AbsoluteUri);
            return Task.FromResult(text() is { } t
                ? new HttpResponseMessage { Content = new StringContent(t) }
                : new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
        }
    }

    [Fact]
    public async Task Only_a_copy_that_passes_is_kept_and_the_last_good_one_stays()
    {
        var folder = Path.Combine(Path.GetTempPath(), "dungaw-youtube-" + Guid.NewGuid().ToString("N"));
        try
        {
            string? served = null;
            var lists = new FilterLists(folder, new HttpClient(new Site(() => served)));
            // Nothing downloaded yet: the built-in copy, and a download is due.
            Assert.Same(YouTubeRules.Bundled, lists.CurrentYouTubeRules());
            Assert.True(lists.YouTubeRulesNeedRefresh(DateTime.UtcNow));

            served = With("skipButtons", new JsonArray(".new-skip-button"));
            Assert.True(await lists.DownloadYouTubeRulesAsync());
            Assert.Equal([".new-skip-button"], lists.CurrentYouTubeRules().SkipButtons);
            Assert.False(lists.YouTubeRulesNeedRefresh(DateTime.UtcNow.AddHours(7)));
            Assert.True(lists.YouTubeRulesNeedRefresh(DateTime.UtcNow.AddHours(9)));

            // The same again: nothing new to use.
            Assert.False(await lists.DownloadYouTubeRulesAsync());

            // A hostile copy, then a missing one: the last good copy stays.
            served = With("hide", new JsonArray("a } * { display: none"));
            Assert.False(await lists.DownloadYouTubeRulesAsync());
            served = null;
            Assert.False(await lists.DownloadYouTubeRulesAsync());
            Assert.Equal([".new-skip-button"], lists.CurrentYouTubeRules().SkipButtons);

            // A copy on disk spoiled by hand: the built-in one.
            File.WriteAllText(Path.Combine(folder, "youtube.json"), "{ broken");
            Assert.Same(YouTubeRules.Bundled, lists.CurrentYouTubeRules());
        }
        finally { Directory.Delete(folder, true); }
    }
}
