using System.Text.Json;
using Dungaw.Store;
using Dungaw.Updates;
using Dungaw.Wall;

namespace Dungaw.Tests;

public class WelcomeTests
{
    static Settings Read(string json) => JsonSerializer.Deserialize(json, StoreJson.Default.Settings)!;
    static string Write(Settings settings) => JsonSerializer.Serialize(settings, StoreJson.Default.Settings);

    [Fact]
    public void Someone_new_gets_the_welcome()
    {
        var settings = new Settings();
        Assert.True(settings.WelcomeDue);
        Assert.False(settings.UsedBefore);
    }

    [Theory]
    // Seen through, or skipped, before welcomes were counted.
    [InlineData("""{ "welcomed": true, "seenVersion": "1.1.24" }""")]
    // From before there was a welcome at all.
    [InlineData("""{ "seenVersion": "1.0.3" }""")]
    // The one before this one.
    [InlineData("""{ "welcomed": true, "welcomeSeen": 1 }""")]
    public void Someone_who_used_Dungaw_before_gets_it_once_more(string json)
    {
        var settings = Read(json);
        Assert.True(settings.UsedBefore);
        Assert.True(settings.WelcomeDue);
        settings.SeeWelcome();
        Assert.False(settings.WelcomeDue);
    }

    [Fact]
    public void Seen_it_stays_seen_after_a_restart()
    {
        var settings = new Settings();
        settings.SeeWelcome();
        var json = Write(settings);
        Assert.False(Read(json).WelcomeDue);
        // Worked out, not written down.
        Assert.DoesNotContain("welcomeDue", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("usedBefore", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Closing_Dungaw_halfway_brings_it_back()
    {
        var settings = new Settings { Theme = Theme.Dark };
        Assert.True(Read(Write(settings)).WelcomeDue);
    }
}

public class UpdateNoticeTests
{
    [Theory]
    [InlineData(UpdateState.Downloading, UpdateNotice.Downloading)]
    [InlineData(UpdateState.Checking, UpdateNotice.Downloading)]
    [InlineData(UpdateState.Ready, UpdateNotice.Ready)]
    [InlineData(UpdateState.Failed, UpdateNotice.Failed)]
    [InlineData(UpdateState.UpToDate, UpdateNotice.None)]
    [InlineData(UpdateState.NotInstalled, UpdateNotice.None)]
    public void Says_where_a_found_update_has_got(UpdateState state, UpdateNotice expected) =>
        Assert.Equal(expected, UpdateNotices.For(state, "1.1.26", later: false, busy: false));

    [Theory]
    [InlineData(UpdateState.Checking)]
    [InlineData(UpdateState.Failed)]
    [InlineData(UpdateState.UpToDate)]
    public void Says_nothing_while_none_is_found(UpdateState state) =>
        Assert.Equal(UpdateNotice.None, UpdateNotices.For(state, null, later: false, busy: false));

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Stays_away_after_Later_and_while_something_else_is_up(bool later, bool busy) =>
        Assert.Equal(UpdateNotice.None, UpdateNotices.For(UpdateState.Ready, "1.1.26", later, busy));
}

public class LightShapesTests
{
    [Fact]
    public void The_beam_is_two_shafts_with_the_frame_between_them()
    {
        Assert.Equal(0, LightShapes.AcrossAt(0.5), 2);
        Assert.Equal(1, LightShapes.AcrossAt(0.25), 2);
        Assert.Equal(1, LightShapes.AcrossAt(0.75), 2);
        Assert.Equal(0, LightShapes.AcrossAt(0), 2);
        Assert.Equal(0, LightShapes.AcrossAt(1), 2);
    }

    [Fact]
    public void And_fades_along_its_length_past_the_crossbar()
    {
        Assert.True(LightShapes.AlongAt(0) > 0.9);
        Assert.Equal(0, LightShapes.AlongAt(0.3), 2);
        Assert.True(LightShapes.AlongAt(0.5) < LightShapes.AlongAt(0.2));
        Assert.Equal(0, LightShapes.AlongAt(1), 2);
    }

    [Fact]
    public void No_light_shows_at_a_pictures_edge()
    {
        var glow = LightShapes.Glow(32);
        Assert.Equal(32 * 32 * 4, glow.Length);
        Assert.Equal(0, glow[3]);
        Assert.True(glow[(16 * 32 + 16) * 4 + 3] > 200);
        var beam = LightShapes.Beam(200, 60);
        for (int y = 0; y < 60; y++) Assert.True(beam[y * 200 * 4 + 3] < 4, $"row {y}");
    }
}
