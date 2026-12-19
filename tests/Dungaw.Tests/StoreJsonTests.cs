using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Dungaw.Store;
using Dungaw.Transfers;

namespace Dungaw.Tests;

/// The files are written by code generated when the app is built (for Native AOT);
/// they must come out exactly as the reflection-based serializer wrote them before.
public class StoreJsonTests
{
    static readonly JsonSerializerOptions Before = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    static void Same<T>(T value, JsonTypeInfo<T> type)
    {
        var old = JsonSerializer.Serialize(value, Before);
        Assert.Equal(old, JsonSerializer.Serialize(value, type));
        // And what was written before reads back the same.
        Assert.Equal(old, JsonSerializer.Serialize(JsonSerializer.Deserialize(old, type), type));
    }

    [Fact]
    public void Settings_are_written_as_before()
    {
        Same(new Settings(), StoreJson.Default.Settings);
        var changed = new Settings { Theme = Theme.Dark, BlockerOn = false };
        changed.BlockerOffSites.Add("example.com");
        Same(changed, StoreJson.Default.Settings);
    }

    [Fact]
    public void Downloads_stop_asking_where_once_for_existing_settings()
    {
        // What every older settings file holds: the old default, saved as on.
        var old = JsonSerializer.Deserialize("""{"downloads":{"askWhere":true}}""", StoreJson.Default.Settings)!;
        Assert.True(old.Downloads.AskWhere);
        Assert.True(old.Upgrade());
        Assert.False(old.Downloads.AskWhere);
        Assert.Equal(Settings.CurrentRevision, old.Revision);

        // Turned back on afterwards, it stays on: the change runs once.
        old.Downloads.AskWhere = true;
        var saved = JsonSerializer.Deserialize(JsonSerializer.Serialize(old, StoreJson.Default.Settings), StoreJson.Default.Settings)!;
        Assert.False(saved.Upgrade());
        Assert.True(saved.Downloads.AskWhere);

        Assert.False(new Settings().Downloads.AskWhere);
    }

    [Fact]
    public void Lists_uBlock_has_on_by_default_are_turned_on_once_for_chosen_lists_too()
    {
        // Strict, chosen before the three lists existed.
        var strict = JsonSerializer.Deserialize("""{"revision":1,"enabledLists":["easylist","ublock","ublock-annoyances"]}""",
            StoreJson.Default.Settings)!;
        Assert.True(strict.Upgrade());
        Assert.Equal(["easylist", "ublock", "ublock-annoyances", "ublock-badware", "ublock-unbreak", "urlhaus"], strict.EnabledLists);

        // Turned off afterwards, it stays off.
        strict.EnabledLists!.Remove("urlhaus");
        Assert.False(strict.Upgrade());
        Assert.DoesNotContain("urlhaus", strict.EnabledLists);

        // Standard (each list's default): nothing saved to change, and all three are on by default.
        var standard = new Settings();
        Assert.True(standard.Upgrade());
        Assert.Null(standard.EnabledLists);
        Assert.All(Settings.ListsAddedIn2, id => Assert.True(Dungaw.Shield.FilterLists.Known.Single(l => l.Id == id).OnByDefault));
    }

    [Theory]
    // Never touched: as every older settings file holds it.
    [InlineData("""{"source":"none","effect":"none","size":4,"contrast":1,"colored":true,"ramp":"classic"}""", "builtin:scarlet-tree", Wall.Effect.Atkinson)]
    // Tried, then turned off; and one that's on.
    [InlineData("""{"source":"none","effect":"dithered"}""", "none", Wall.Effect.Dithered)]
    [InlineData("""{"source":"builtin:lake","effect":"none"}""", "builtin:lake", Wall.Effect.None)]
    public void The_new_wall_reaches_those_who_never_chose_one_once(string wall, string source, Wall.Effect effect)
    {
        var settings = JsonSerializer.Deserialize($$"""{"revision":2,"wall":{{wall}}}""", StoreJson.Default.Settings)!;
        Assert.True(settings.Upgrade());
        Assert.Equal((source, effect), (settings.Wall.Source, settings.Wall.Effect));

        // Turned off afterwards, it stays off.
        (settings.Wall.Source, settings.Wall.Effect) = ("none", Wall.Effect.None);
        Assert.False(settings.Upgrade());
        Assert.Equal("none", settings.Wall.Source);
    }

    [Fact]
    public void Session_is_written_as_before()
    {
        var space = new SavedSpace { Name = "Work", Profile = "work", SelectedIndex = 1 };
        space.Tabs.Add(new SavedTab { Url = "https://example.com/", Title = "Example", Pinned = true });
        space.Tabs.Add(new SavedTab { Url = "https://example.org/", Title = "Org" });
        space.Splits.Add(new SavedSplit { Left = 0, Right = 1, Ratio = 0.4 });
        Same(new SessionState { Spaces = [space], ActiveSpace = space.Id }, StoreJson.Default.SessionState);
        Same(new SessionState(), StoreJson.Default.SessionState);
    }

    [Fact]
    public void Sites_bookmarks_history_and_hidden_are_written_as_before()
    {
        var site = new SitePrefs { KeepAwake = true, Muted = true };
        site.Permissions["Camera"] = SiteDecision.Block;
        site.Permissions["Notifications"] = SiteDecision.Allow;
        Same(new Dictionary<string, SitePrefs> { ["example.com"] = site }, StoreJson.Default.DictionaryStringSitePrefs);
        Same(new List<Bookmark> { new() }, StoreJson.Default.ListBookmark);
        Same(new List<Visit> { new() }, StoreJson.Default.ListVisit);
        Same(new Dictionary<string, List<HiddenEntry>> { ["example.com"] = [new()] },
            StoreJson.Default.DictionaryStringListHiddenEntry);
        Same(new ReaderPrefs(), StoreJson.Default.ReaderPrefs);
    }

    [Fact]
    public void Download_resume_state_is_written_as_before()
    {
        Same(new ResumeState
        {
            OriginalUrl = "https://example.com/f.zip", FinalUrl = "https://cdn.example.com/f.zip",
            PartPath = @"C:\f.zip.dungaw-part", Size = 100, LastModified = DateTimeOffset.UnixEpoch,
            Segments = [new SegmentState(0, 50, 20), new SegmentState(50, 100, 60)],
        }, StoreJson.Default.ResumeState);
    }

    [Fact]
    public void Script_text_is_a_javascript_string()
    {
        Assert.Equal("\"a\\u0022\\u003C/script\\u003E\"", JsText.Of("a\"</script>"));
        Assert.Equal("[\"a\",\"b\"]", JsText.Of(["a", "b"]));
        Assert.Equal(JsonSerializer.Serialize("x\ny"), JsText.Of("x\ny"));
    }
}
