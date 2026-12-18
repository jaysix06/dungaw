using Dungaw.Address;

namespace Dungaw.Tests;

public class EngineSuggestionsTests
{
    [Fact]
    public void ReadsOpenSearchJson()
    {
        var found = EngineSuggestions.Parse("""["weath",["weather","weather today","weather radar"]]""", "weath");
        Assert.Equal(["weather", "weather today", "weather radar"], found);
    }

    [Fact]
    public void IgnoresWhatComesAfterTheList()
    {
        // Google and Bing add descriptions and relevance after the list.
        var found = EngineSuggestions.Parse(
            """["weath",["weather","weather today"],[],{"google:suggestsubtypes":[[512]]}]""", "weath");
        Assert.Equal(["weather", "weather today"], found);
    }

    [Fact]
    public void LeavesOutTheTypedTextRepeatsAndBlanks()
    {
        var found = EngineSuggestions.Parse("""["Rain",["rain","Rain gauge","rain gauge","",7,"rain radar"]]""", "Rain");
        Assert.Equal(["Rain gauge", "rain radar"], found);
    }

    [Fact]
    public void StopsAtTheLimit()
    {
        var found = EngineSuggestions.Parse("""["a",["a1","a2","a3","a4","a5","a6"]]""", "a", limit: 4);
        Assert.Equal(4, found.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("""{"q":"a"}""")]
    [InlineData("""["a"]""")]
    [InlineData("""["a","b"]""")]
    public void AnythingElseIsNone(string json) => Assert.Empty(EngineSuggestions.Parse(json, "a"));

    [Theory]
    [InlineData("how to bake bread", true)]
    [InlineData("weather", true)]
    [InlineData("node.js", true)]
    [InlineData("example.com", false)]
    [InlineData("https://intranet.corp/secret", false)]
    [InlineData("localhost:3000", false)]
    [InlineData("localhost", false)]
    [InlineData("192.168.1", false)]
    [InlineData(@"C:\Users\me", false)]
    [InlineData("   ", false)]
    public void SendsWordsNotAddresses(string typed, bool online) =>
        Assert.Equal(online, Omnibox.MaySuggestOnline(typed));

    [Fact]
    public void EveryEngineHasSuggestions()
    {
        foreach (var engine in Omnibox.Engines)
        {
            var url = engine.SuggestUrlFor("a b&c");
            Assert.NotNull(url);
            Assert.Contains("a%20b%26c", url);
            Assert.StartsWith("https://", url);
        }
    }
}
