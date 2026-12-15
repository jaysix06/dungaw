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
    [InlineData(false)] // Its quick fixes can't be had: the list itself is still kept.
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
            Assert.False(lists.NeedsRefresh(ublock, DateTime.UtcNow.AddHours(7)));
            Assert.True(lists.NeedsRefresh(ublock, DateTime.UtcNow.AddHours(9)));
        }
        finally { Directory.Delete(folder, true); }
    }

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
