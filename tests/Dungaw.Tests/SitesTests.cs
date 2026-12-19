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
    public void Background_and_popups()
    {
        var s = new Sites();
        s.SetBackground("music.example.com", SiteBackground.AlwaysAwake);
        s.SetAllowPopups("bank.test", true);
        Assert.Equal(SiteBackground.AlwaysAwake, s.Background("example.com"));
        Assert.True(s.AllowPopups("www.bank.test"));
        Assert.Equal(SiteBackground.Automatic, s.Background("bank.test"));
        Assert.Equal(new[] { "bank.test", "example.com" }, s.Known);
        s.Forget("bank.test");
        Assert.False(s.AllowPopups("bank.test"));
    }

    [Theory]
    [InlineData(SiteBackground.Automatic, "news.example", true, true)]
    [InlineData(SiteBackground.Automatic, "mail.google.com", false, true)] // chat and mail: sleep, never freeze
    [InlineData(SiteBackground.AlwaysAwake, "news.example", false, false)]
    [InlineData(SiteBackground.AlwaysAwake, "web.whatsapp.com", false, false)]
    [InlineData(SiteBackground.LetSleep, "web.whatsapp.com", true, true)]  // overrides the built-in list
    [InlineData(SiteBackground.LetSleep, "news.example", true, true)]
    public void What_each_background_choice_allows(SiteBackground choice, string host, bool freeze, bool sleep)
    {
        Assert.Equal(freeze, SiteBackgrounds.MayFreeze(choice, host));
        Assert.Equal(sleep, SiteBackgrounds.MaySleep(choice));
    }

    [Fact]
    public void Sites_kept_awake_before_stay_awake_and_the_old_name_isnt_written()
    {
        var json = """{"chat.example":{"permissions":{},"keepAwake":true},"other.example":{"keepAwake":false,"muted":true}}""";
        var read = System.Text.Json.JsonSerializer.Deserialize(json, StoreJson.Default.DictionaryStringSitePrefs)!;
        var sites = new Sites(read);
        Assert.Equal(SiteBackground.AlwaysAwake, sites.Background("chat.example"));
        Assert.Equal(SiteBackground.Automatic, sites.Background("other.example"));

        var written = System.Text.Json.JsonSerializer.Serialize(sites.Snapshot(), StoreJson.Default.DictionaryStringSitePrefs);
        Assert.DoesNotContain("keepAwake", written);
        Assert.Contains("\"background\": \"alwaysAwake\"", written);
        var again = new Sites(System.Text.Json.JsonSerializer.Deserialize(written, StoreJson.Default.DictionaryStringSitePrefs)!);
        Assert.Equal(SiteBackground.AlwaysAwake, again.Background("chat.example"));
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
        s.SetBackground("a.test", SiteBackground.LetSleep);
        s.SetDecision("a.test", "Camera", SiteDecision.Allow);
        s.Forget("a.test");
        Assert.Equal(3, n);
    }
}
