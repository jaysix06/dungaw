namespace Dungaw.Shield;

/// The blocker as the welcome offers it: off, the lists that are on by default,
/// or those and the lists that also hide cookie banners and pop-ups.
public enum BlockerLevel { Off, Standard, Strict }

public static class BlockerLevels
{
    /// What Strict adds to the default lists.
    public static readonly IReadOnlyList<string> StrictExtras = ["ublock-annoyances", "easylist-cookie"];

    /// The lists for a level, as Settings.EnabledLists keeps them. Null means each
    /// list's default (Standard); Off leaves the lists as they are.
    public static List<string>? ListsFor(BlockerLevel level, List<string>? current) => level switch
    {
        BlockerLevel.Standard => null,
        BlockerLevel.Strict => [.. Defaults(), .. StrictExtras],
        _ => current,
    };

    /// The level the settings amount to. A hand-picked set that is neither the
    /// defaults nor the defaults plus Strict's extras counts as Standard if it holds
    /// the defaults' lists, and Strict if it also holds Strict's.
    public static BlockerLevel LevelOf(bool on, List<string>? enabled)
    {
        if (!on) return BlockerLevel.Off;
        if (enabled is null) return BlockerLevel.Standard;
        return StrictExtras.All(enabled.Contains) ? BlockerLevel.Strict : BlockerLevel.Standard;
    }

    /// The lists that are on unless chosen otherwise (Standard).
    public static IEnumerable<string> Defaults() => FilterLists.Known.Where(l => l.OnByDefault).Select(l => l.Id);
}
