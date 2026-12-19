using Dungaw.Commands;

namespace Dungaw.Tests;

public class CommandTests
{
    [Theory]
    [InlineData("Ctrl+Shift+H", true, true, false, "H", 0x48, "KeyH", "cs:KeyH")]
    [InlineData("ctrl+alt+r", true, false, true, "R", 0x52, "KeyR", "ca:KeyR")]
    [InlineData("Alt+Left", false, false, true, "Left", 0x25, "ArrowLeft", "a:ArrowLeft")]
    [InlineData("Ctrl+,", true, false, false, ",", 0xBC, "Comma", "c:Comma")]
    [InlineData("Ctrl+[", true, false, false, "[", 0xDB, "BracketLeft", "c:BracketLeft")]
    [InlineData("F5", false, false, false, "F5", 0x74, "F5", ":F5")]
    [InlineData("Ctrl+9", true, false, false, "9", 0x39, "Digit9", "c:Digit9")]
    public void Parses_keys(string text, bool ctrl, bool shift, bool alt, string key, int vk, string code, string pageId)
    {
        var s = Shortcut.Parse(text)!;
        Assert.Equal((ctrl, shift, alt, key), (s.Ctrl, s.Shift, s.Alt, s.Key));
        Assert.Equal(vk, s.VirtualKey);
        Assert.Equal(code, s.Code);
        Assert.Equal(pageId, s.PageId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl+")]
    [InlineData("Hyper+K")]
    [InlineData("Ctrl+Shift+NotAKey")]
    public void Rejects_nonsense(string text) => Assert.Null(Shortcut.Parse(text));

    [Fact]
    public void Writes_back_in_a_fixed_order() =>
        Assert.Equal("Ctrl+Shift+Alt+K", Shortcut.Parse("alt+shift+ctrl+k")!.ToString());

    [Fact]
    public void Only_ctrl_or_alt_combinations_are_taken_from_pages()
    {
        Assert.True(Shortcut.Parse("Ctrl+K")!.TakenFromPages);
        Assert.True(Shortcut.Parse("Alt+Left")!.TakenFromPages);
        Assert.False(Shortcut.Parse("F5")!.TakenFromPages);
        Assert.False(Shortcut.Parse("Shift+F5")!.TakenFromPages);
    }

    [Fact]
    public void Default_table_parses_and_has_no_conflicts()
    {
        foreach (var command in CommandTable.All)
            foreach (var key in command.DefaultKeys)
                Assert.True(Shortcut.Parse(key) is not null, $"{command.Id}: {key}");
        Assert.Empty(CommandTable.Conflicts());
        Assert.Equal(CommandTable.All.Count, CommandTable.All.Select(c => c.Id).Distinct().Count());
    }

    [Theory]
    [InlineData("Ctrl+Shift+H")]
    [InlineData("Alt+Left")]
    [InlineData("Ctrl+,")]
    [InlineData("Ctrl+Alt+\\")]
    [InlineData("F5")]
    [InlineData("Ctrl+Alt+PageDown")]
    [InlineData("Shift+9")]
    public void Keys_as_pressed_read_back_the_same(string text)
    {
        var s = Shortcut.Parse(text)!;
        Assert.Equal(s, Shortcut.FromVirtualKey(s.VirtualKey, s.Ctrl, s.Shift, s.Alt));
    }

    [Fact]
    public void Keys_shortcuts_cant_use_read_as_nothing()
    {
        Assert.Null(Shortcut.FromVirtualKey(0x10, true, false, false)); // Shift on its own
        Assert.Null(Shortcut.FromVirtualKey(0x5B, false, false, false)); // the Windows key
    }

    [Fact]
    public void Every_command_sits_under_a_known_group()
    {
        foreach (var command in CommandTable.All)
            Assert.Contains(CommandTable.GroupOf(command), CommandTable.Groups);
        Assert.All(CommandTable.Groups, g => Assert.Contains(CommandTable.All, c => CommandTable.GroupOf(c) == g));
    }

    [Fact]
    public void Old_sessions_move_into_a_first_space()
    {
        var old = new Dungaw.Store.SessionState
        {
            Tabs = [new() { Url = "https://a.test" }, new() { Url = "https://b.test", Pinned = true }],
            SelectedIndex = 1,
        };
        var space = Assert.Single(old.SpacesOrMigrated());
        Assert.Equal("Home", space.Name);
        Assert.Equal(2, space.Tabs.Count);
        Assert.Equal(1, space.SelectedIndex);
        Assert.Single(new Dungaw.Store.SessionState().SpacesOrMigrated());
    }

    [Fact]
    public void Ctrl_shift_r_reloads_without_the_cache()
    {
        var bound = CommandTable.Bindings().Where(b => b.Keys.ToString() == "Ctrl+Shift+R").Select(b => b.Command.Id);
        Assert.Equal(new[] { "reloadorigin" }, bound);
        Assert.Equal("Ctrl+Alt+R", CommandTable.KeyFor("reader"));
    }

    [Theory]
    [InlineData("Ctrl+S", "save")]
    [InlineData("Ctrl+Q", "fold")]
    [InlineData("Ctrl+Shift+C", "inspect")]
    [InlineData("F12", "inspect")]
    [InlineData("Ctrl+Alt+C", "copyurl")]
    [InlineData("Ctrl+W", "close")]
    public void Keys_people_already_know_do_what_they_expect(string keys, string id)
    {
        var bound = CommandTable.Bindings().Where(b => b.Keys.ToString() == keys).Select(b => b.Command.Id);
        Assert.Equal(new[] { id }, bound);
    }

    [Fact]
    public void Keys_people_changed_themselves_stay_theirs()
    {
        var overrides = new Dictionary<string, List<string>> { ["fold"] = ["Ctrl+B"], ["copyurl"] = ["Ctrl+Shift+C"] };
        Assert.Equal("Ctrl+B", CommandTable.KeyFor("fold", overrides));
        Assert.Equal("Ctrl+Shift+C", CommandTable.KeyFor("copyurl", overrides));
        // Their old Copy address key now also means Inspect, and Settings says so.
        var clash = Assert.Single(CommandTable.Conflicts(overrides));
        Assert.Equal("Ctrl+Shift+C", clash.Key);
    }

    [Fact]
    public void Save_and_inspect_reach_pages_too()
    {
        Assert.True(Shortcut.Parse(CommandTable.KeyFor("save"))!.TakenFromPages);
        Assert.True(Shortcut.Parse(CommandTable.KeyFor("inspect"))!.TakenFromPages);
    }

    [Fact]
    public void Overrides_replace_defaults_and_conflicts_are_found()
    {
        var overrides = new Dictionary<string, List<string>> { ["hide"] = ["Ctrl+K"] };
        var hide = CommandTable.Bindings(overrides).Where(b => b.Command.Id == "hide").Select(b => b.Keys.ToString());
        Assert.Equal(new[] { "Ctrl+K" }, hide);
        var conflict = Assert.Single(CommandTable.Conflicts(overrides));
        Assert.Equal("Ctrl+K", conflict.Key);
    }
}
