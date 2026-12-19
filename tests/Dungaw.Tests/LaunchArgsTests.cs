namespace Dungaw.Tests;

public class LaunchArgsTests
{
    [Fact]
    public void The_jump_lists_tasks_are_read()
    {
        var tab = LaunchArgs.Parse(@"""C:\Users\me\AppData\Local\DungawBrowser\current\Dungaw.exe"" --new-tab");
        Assert.True(tab.NewTab);
        Assert.False(tab.NewPrivateTab);
        Assert.Empty(tab.Addresses);
        Assert.False(tab.IsEmpty);

        var priv = LaunchArgs.Parse(["--new-private-tab"]);
        Assert.True(priv.NewPrivateTab);
        Assert.False(priv.NewTab);
    }

    [Fact]
    public void Addresses_come_through_and_switches_arent_taken_for_them()
    {
        var launch = LaunchArgs.Parse(@"Dungaw.exe --new-tab https://example.com/a ""example.org"" -flag");
        Assert.Equal(["https://example.com/a", "https://example.org"], launch.Addresses);
        Assert.True(launch.NewTab);
    }

    [Fact]
    public void Nothing_asked_is_empty()
    {
        Assert.True(LaunchArgs.Parse("").IsEmpty);
        Assert.True(LaunchArgs.Parse(@"""C:\Program Files\Dungaw\Dungaw.exe""").IsEmpty);
        Assert.True(LaunchArgs.None.IsEmpty);
        // Velopack's own switches mean nothing here.
        Assert.True(LaunchArgs.Parse("--veloapp-updated").IsEmpty);
    }

    [Fact]
    public void Splits_as_windows_does() =>
        Assert.Equal(["a b", "c", "d"], LaunchArgs.SplitCommandLine(@"""a b"" c   d"));
}
