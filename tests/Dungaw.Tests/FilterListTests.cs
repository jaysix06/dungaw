using Dungaw.Shield;
using Xunit;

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
