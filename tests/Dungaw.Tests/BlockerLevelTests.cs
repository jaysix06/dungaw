using Dungaw.Shield;

namespace Dungaw.Tests;

public class BlockerLevelTests
{
    static readonly List<string> Defaults = FilterLists.Known.Where(l => l.OnByDefault).Select(l => l.Id).ToList();

    [Fact]
    public void Standard_is_each_lists_default()
    {
        Assert.Null(BlockerLevels.ListsFor(BlockerLevel.Standard, ["easylist"]));
        Assert.Equal(BlockerLevel.Standard, BlockerLevels.LevelOf(true, null));
    }

    [Fact]
    public void Strict_is_the_defaults_and_the_annoyance_and_cookie_lists()
    {
        var lists = BlockerLevels.ListsFor(BlockerLevel.Strict, null)!;
        Assert.All(Defaults, id => Assert.Contains(id, lists));
        Assert.Contains("ublock-annoyances", lists);
        Assert.Contains("easylist-cookie", lists);
        Assert.Equal(BlockerLevel.Strict, BlockerLevels.LevelOf(true, lists));
    }

    [Fact]
    public void Strict_lists_are_all_known()
    {
        var known = FilterLists.Known.Select(l => l.Id).ToHashSet();
        Assert.All(BlockerLevels.ListsFor(BlockerLevel.Strict, null)!, id => Assert.Contains(id, known));
    }

    [Fact]
    public void Off_keeps_the_lists_chosen()
    {
        List<string> mine = ["easylist", "easylist-cookie"];
        Assert.Same(mine, BlockerLevels.ListsFor(BlockerLevel.Off, mine));
        Assert.Equal(BlockerLevel.Off, BlockerLevels.LevelOf(false, mine));
    }

    [Fact]
    public void A_hand_picked_set_without_both_extras_is_standard()
    {
        Assert.Equal(BlockerLevel.Standard, BlockerLevels.LevelOf(true, ["easylist", "easylist-cookie"]));
    }
}
