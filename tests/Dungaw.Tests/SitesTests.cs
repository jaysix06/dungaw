using Dungaw.Store;

namespace Dungaw.Tests;

public class SitesTests
{
    [Fact]
    public void Decisions_are_per_site_not_per_host()
    {
        var s = new Sites();
        s.SetDecision("meet.example.com", "Camera", SiteDecision.Allow);
        Assert.Equal(SiteDecision.Allow, s.Decision("www.example.com", "Camera"));
        Assert.Equal(SiteDecision.Ask, s.Decision("www.example.com", "Microphone"));
        Assert.Equal(SiteDecision.Ask, s.Decision("other.test", "Camera"));
    }

    [Fact]
    public void Ask_removes_a_decision_and_empty_sites_are_not_saved()
    {
        var s = new Sites();
        s.SetDecision("a.test", "Geolocation", SiteDecision.Block);
        s.SetDecision("a.test", "Geolocation", SiteDecision.Ask);
        Assert.Empty(s.Snapshot());
    }

    [Fact]
    public void Keep_awake_and_popups()
    {
        var s = new Sites();
        s.SetKeepAwake("music.example.com", true);
        s.SetAllowPopups("bank.test", true);
        Assert.True(s.KeepAwake("example.com"));
        Assert.True(s.AllowPopups("www.bank.test"));
        Assert.False(s.KeepAwake("bank.test"));
        Assert.Equal(new[] { "bank.test", "example.com" }, s.Known);
        s.Forget("bank.test");
        Assert.False(s.AllowPopups("bank.test"));
    }

    [Fact]
    public void Muting_covers_the_whole_site_and_is_saved_until_unmuted()
    {
        var s = new Sites();
        s.SetMuted("music.youtube.com", true);
        Assert.True(s.Muted("www.youtube.com"));
        Assert.False(s.Muted("vimeo.com"));
        Assert.Contains("youtube.com", s.Snapshot().Keys);
        s.SetMuted("youtube.com", false);
        Assert.False(s.Muted("music.youtube.com"));
        Assert.Empty(s.Snapshot());
    }

    [Fact]
    public void Changed_fires()
    {
        var s = new Sites();
        int n = 0;
        s.Changed += () => n++;
        s.SetKeepAwake("a.test", true);
        s.SetDecision("a.test", "Camera", SiteDecision.Allow);
        s.Forget("a.test");
        Assert.Equal(3, n);
    }
}
