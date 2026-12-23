using Dungaw.Shield;

namespace Dungaw.Tests;

public class HostSetTests
{
    [Fact]
    public void Holds_exactly_the_names_it_was_given()
    {
        var names = Enumerable.Range(0, 5000).Select(i => $"ads{i}.example{i % 7}.com").ToHashSet();
        var set = new HostSet(names);
        Assert.Equal(5000, set.Count);
        Assert.All(names, n => Assert.True(set.Contains(n)));
        Assert.All(Enumerable.Range(5000, 5000), i => Assert.False(set.Contains($"ads{i}.example{i % 7}.com")));
        Assert.False(set.Contains("ads1.example1.co"));
        Assert.False(set.Contains("ds1.example1.com"));
        Assert.False(set.Contains(""));
    }

    [Fact]
    public void Holds_names_that_are_long_or_not_ascii()
    {
        var longest = new string('a', 255);
        var tooLong = new string('a', 256);
        var set = new HostSet(new HashSet<string> { "bücher.example", longest, tooLong, "ads.example" });
        Assert.Equal(4, set.Count);
        Assert.True(set.Contains("bücher.example"));
        Assert.True(set.Contains(longest));
        Assert.True(set.Contains(tooLong));
        Assert.True(set.Contains("ads.example"));
        Assert.False(set.Contains("bucher.example"));
        Assert.False(set.Contains(new string('a', 254)));
        Assert.False(set.Contains(new string('a', 257)));
    }

    [Fact]
    public void Can_be_empty_or_hold_one()
    {
        Assert.False(new HostSet(new HashSet<string>()).Contains("a.com"));
        Assert.True(new HostSet(new HashSet<string> { "a.com" }).Contains("a.com"));
        Assert.False(new HostSet(new HashSet<string> { "a.com" }).Contains("b.com"));
        Assert.False(new HostSet(new HashSet<string> { "é.com" }).Contains("a.com"));
    }
}
