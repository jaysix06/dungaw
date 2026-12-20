using Dungaw.Shield;

namespace Dungaw.Tests;

public class FilterListTests
{
    static readonly Uri List = new("https://ublockorigin.github.io/uAssets/filters/filters.txt");

    static Func<Uri, Task<string?>> Files(Dictionary<string, string> files) =>
        uri => Task.FromResult(files.TryGetValue(uri.AbsoluteUri, out var text) ? text : null);

    [Fact]
    public async Task Includes_are_replaced_by_their_files()
    {
        var text = await FilterLists.PreprocessAsync("||top.example^\n!#include filters-2024.txt\n||end.example^", List,
            Files(new() { ["https://ublockorigin.github.io/uAssets/filters/filters-2024.txt"] = "||inside.example^\n##.ad" }));
        Assert.Equal(["||top.example^", "||inside.example^", "##.ad", "||end.example^"],
            text.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public async Task Includes_go_three_deep_and_only_beside_the_list()
    {
        var files = new Dictionary<string, string>
        {
            ["https://ublockorigin.github.io/uAssets/filters/a.txt"] = "a\n!#include b.txt",
            ["https://ublockorigin.github.io/uAssets/filters/b.txt"] = "b\n!#include c.txt",
            ["https://ublockorigin.github.io/uAssets/filters/c.txt"] = "c\n!#include d.txt",
            ["https://ublockorigin.github.io/uAssets/filters/d.txt"] = "d",
            ["https://elsewhere.example/x.txt"] = "x",
        };
        var text = await FilterLists.PreprocessAsync("!#include a.txt\n!#include https://elsewhere.example/x.txt", List, Files(files));
        Assert.Equal(["a", "b", "c"], text.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    sealed class Site(Dictionary<string, string> files) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            Task.FromResult(files.TryGetValue(request.RequestUri!.AbsoluteUri, out var text)
                ? new HttpResponseMessage { Content = new StringContent(text) }
                : new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // Its quick fixes can't be had: the list itself is still kept, and asked for again.
    public async Task Ublocks_list_comes_with_its_quick_fixes(bool quickFixesThere)
    {
        var folder = Path.Combine(Path.GetTempPath(), "dungaw-lists-" + Guid.NewGuid().ToString("N"));
        try
        {
            var ublock = FilterLists.Known.Single(l => l.Id == "ublock");
            var pad = "\n! " + new string('-', 64);
            var files = new Dictionary<string, string> { [ublock.Url] = "||main.example^" + pad };
            if (quickFixesThere)
                files[ublock.AlsoUrl!] = "!#if env_firefox\n||firefox.example^\n!#endif\nwww.youtube.com##+js(nano-stb, [native code], 17000, 0.001)" + pad;
            var lists = new FilterLists(folder, new HttpClient(new Site(files)));
            Assert.True(await lists.DownloadAsync(ublock));

            var text = lists.Cached(ublock)!;
            Assert.Contains("||main.example^", text);
            Assert.DoesNotContain("firefox.example", text);
            var calls = FilterSet.FromLists([text]).Scriptlets.For("www.youtube.com");
            Assert.Equal(quickFixesThere ? ["nano-setTimeout-booster"] : [], calls.Select(c => c.Name));
            Assert.Equal(!quickFixesThere, lists.NeedsRefresh(ublock, DateTime.UtcNow.AddHours(7)));
            Assert.True(lists.NeedsRefresh(ublock, DateTime.UtcNow.AddHours(9)));
        }
        finally { Directory.Delete(folder, true); }
    }

    static readonly string Pad = "\n! " + new string('-', 64);

    /// Answers each address as told: text, or a failure of some kind.
    sealed class Answers(Dictionary<string, Func<HttpResponseMessage>> by) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            Task.FromResult(by[request.RequestUri!.AbsoluteUri]());
    }

    static Func<HttpResponseMessage> Text(string text) => () => new HttpResponseMessage { Content = new StringContent(text) };

    static Func<HttpResponseMessage> Failure(string kind) => kind switch
    {
        "busy" => () => new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable),
        "missing" => () => new HttpResponseMessage(System.Net.HttpStatusCode.NotFound),
        "a web page" => Text("<!doctype html><html><body>Sign in to this network" + Pad + "</body></html>"),
        "cut off" => () => throw new HttpRequestException("The connection was closed."),
        "too slow" => () => throw new TaskCanceledException("Timed out."),
        _ => throw new ArgumentException(kind),
    };

    static async Task InFolder(Func<string, Task> test)
    {
        var folder = Path.Combine(Path.GetTempPath(), "dungaw-lists-" + Guid.NewGuid().ToString("N"));
        try { await test(folder); }
        finally { Directory.Delete(folder, true); }
    }

    static int YouTubeFixes(FilterLists lists, FilterListInfo list) =>
        FilterSet.FromLists([lists.Cached(list)!]).Scriptlets.For("www.youtube.com").Count;

    [Theory]
    [InlineData("busy")]
    [InlineData("missing")]
    [InlineData("a web page")]
    [InlineData("cut off")]
    [InlineData("too slow")]
    public Task A_list_keeps_its_last_whole_copy_when_its_quick_fixes_fail(string kind) => InFolder(async folder =>
    {
        var ublock = FilterLists.Known.Single(l => l.Id == "ublock");
        var answers = new Dictionary<string, Func<HttpResponseMessage>>
        {
            [ublock.Url] = Text("||first.example^" + Pad),
            [ublock.AlsoUrl!] = Text("www.youtube.com##+js(nano-stb, [native code], 17000, 0.001)" + Pad),
        };
        var lists = new FilterLists(folder, new HttpClient(new Answers(answers)));
        Assert.True(await lists.DownloadAsync(ublock));

        // Nine hours on, the list itself can be had but not its quick fixes.
        var path = Path.Combine(folder, "ublock.txt");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(-9));
        answers[ublock.Url] = Text("||second.example^" + Pad);
        var working = answers[ublock.AlsoUrl!];
        answers[ublock.AlsoUrl!] = Failure(kind);
        Assert.False(await lists.DownloadAsync(ublock));
        Assert.Contains("||first.example^", lists.Cached(ublock));
        Assert.Equal(1, YouTubeFixes(lists, ublock));
        Assert.True(lists.NeedsRefresh(ublock, DateTime.UtcNow));

        // Days without them: the newer list is worth more than the old fixes, and it's still due.
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-4));
        Assert.True(await lists.DownloadAsync(ublock));
        Assert.Contains("||second.example^", lists.Cached(ublock));
        Assert.True(lists.NeedsRefresh(ublock, DateTime.UtcNow));

        // Back again: whole, and not due until its time.
        answers[ublock.AlsoUrl!] = working;
        Assert.True(await lists.DownloadAsync(ublock));
        Assert.Equal(1, YouTubeFixes(lists, ublock));
        Assert.False(lists.NeedsRefresh(ublock, DateTime.UtcNow.AddHours(7)));
    });

    [Theory]
    [InlineData("busy", true)]
    [InlineData("too slow", true)]
    [InlineData("missing", false)] // Taken down: the list is as whole as it gets.
    public Task A_file_the_list_includes_is_waited_for_unless_its_gone(string kind, bool dueAgain) => InFolder(async folder =>
    {
        var ublock = FilterLists.Known.Single(l => l.Id == "ublock");
        var lists = new FilterLists(folder, new HttpClient(new Answers(new()
        {
            [ublock.Url] = Text("||main.example^\n!#include part.txt" + Pad),
            ["https://ublockorigin.github.io/uAssets/filters/part.txt"] = Failure(kind),
            [ublock.AlsoUrl!] = Text("||quick.example^" + Pad),
        })));
        Assert.True(await lists.DownloadAsync(ublock));
        Assert.Contains("||main.example^", lists.Cached(ublock));
        Assert.Contains("||quick.example^", lists.Cached(ublock));
        Assert.Equal(dueAgain, lists.NeedsRefresh(ublock, DateTime.UtcNow));
    });

    [Theory]
    [InlineData(0, "Updated just now.")]
    [InlineData(1, "Couldn't download A. The rest are up to date.")]
    [InlineData(2, "Couldn't download A and B. The rest are up to date.")]
    [InlineData(3, "Couldn't download 3 of the 4 lists. The rest are up to date.")]
    [InlineData(4, "Couldn't download the lists. Dungaw keeps using what it has.")]
    public void A_refresh_says_what_couldnt_be_downloaded(int failed, string start) =>
        Assert.StartsWith(start, new ListRefresh(4, new[] { "A", "B", "C", "D" }[..failed]).Summary);

    [Fact]
    public async Task Conditions_are_read_as_ublock_on_chromium()
    {
        var text = await FilterLists.PreprocessAsync("""
            always
            !#if env_mobile
            mobile
            !#endif
            !#if env_chromium
            chromium
            !#else
            not-chromium
            !#endif
            !#if !env_firefox && ext_ublock
            ublock-not-firefox
            !#endif
            !#if env_safari || env_edge
            safari-or-edge
            !#endif
            !#if env_firefox
            !#if env_chromium
            nested-in-false
            !#endif
            !#endif
            end
            """, List, Files([]));
        Assert.Equal(["always", "chromium", "ublock-not-firefox", "safari-or-edge", "end"],
            text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()));
    }
}
