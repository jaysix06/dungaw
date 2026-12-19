using Dungaw.Shield;

namespace Dungaw.Tests;

public class NetworkTests
{
    static FilterSet Lists(string text) => FilterSet.FromLists([text]);

    static bool Blocked(FilterSet set, string url, string page = "https://news.example/",
        ResourceType type = ResourceType.Script) =>
        set.Network.Match(Request.Create(url, page, type)).Blocked;

    [Fact]
    public void Host_rule_blocks_host_and_subdomains_only()
    {
        var set = Lists("||doubleclick.net^");
        Assert.True(Blocked(set, "https://doubleclick.net/x.js"));
        Assert.True(Blocked(set, "https://ad.doubleclick.net:443/x.js"));
        Assert.False(Blocked(set, "https://notdoubleclick.net/x.js"));
        Assert.False(Blocked(set, "https://example.com/?u=https://doubleclick.net/"));
    }

    [Fact]
    public void Popup_rules_close_ad_tabs_and_nothing_else()
    {
        // As EasyList and uBlock's lists have them.
        var set = Lists("""
            ||popads.example^$popup
            ||adsterra.example^$popup,third-party
            &zoneid=*&direct=$popup
            ||everything.example^$all
            ||plain.example^
            ||stream.example^$popup,domain=movies.example
            @@||popads.example/allowed^$popup
            """);
        const string page = "https://movies.example/watch/1";
        Assert.Equal(0, set.Stats.Unsupported);
        // A new tab to an ad network: closed.
        Assert.True(Blocked(set, "https://popads.example/go?x=1", page, ResourceType.Popup));
        Assert.True(Blocked(set, "https://adsterra.example/r", page, ResourceType.Popup));
        Assert.True(Blocked(set, "https://redirect.example/c?a=1&zoneid=5&direct=1", page, ResourceType.Popup));
        Assert.True(Blocked(set, "https://everything.example/", page, ResourceType.Popup));
        Assert.True(Blocked(set, "https://stream.example/ad", page, ResourceType.Popup));
        // Its exception, a rule for another site, and a plain rule with no type: left alone.
        Assert.False(Blocked(set, "https://popads.example/allowed", page, ResourceType.Popup));
        Assert.False(Blocked(set, "https://stream.example/ad", "https://other.example/", ResourceType.Popup));
        Assert.False(Blocked(set, "https://plain.example/", page, ResourceType.Popup));
        // First-party: adsterra's own site opening its own page isn't third-party.
        Assert.False(Blocked(set, "https://adsterra.example/r", "https://www.adsterra.example/", ResourceType.Popup));
        // $popup rules don't touch what a page loads; $all does.
        Assert.False(Blocked(set, "https://popads.example/x.js", page, ResourceType.Script));
        Assert.True(Blocked(set, "https://everything.example/x.js", page, ResourceType.Script));
        Assert.True(Blocked(set, "https://plain.example/x.js", page, ResourceType.Script));
    }

    static bool PageBlocked(FilterSet set, string url) =>
        set.Network.Match(Request.Create(url, url, ResourceType.Document)).Blocked;

    [Fact]
    public void Doc_and_all_rules_keep_a_page_from_opening()
    {
        // As uBlock's Badware risks list has them.
        var set = Lists("""
            ||fake-7zip.example^$doc
            ||scam.example^$all
            ||ads.example^
            """);
        Assert.Equal(0, set.Stats.Unsupported);
        Assert.True(PageBlocked(set, "https://fake-7zip.example/download"));
        Assert.True(PageBlocked(set, "https://www.scam.example/"));
        // A plain rule from an ordinary list leaves the page itself alone (a tracking
        // redirect in an email still opens), and $doc leaves what pages load alone.
        Assert.False(PageBlocked(set, "https://ads.example/"));
        Assert.True(Blocked(set, "https://ads.example/x.js"));
        Assert.False(Blocked(set, "https://fake-7zip.example/x.js"));
    }

    [Fact]
    public void The_malware_lists_plain_rules_keep_its_sites_from_opening()
    {
        const string urlhaus = "||malware.example^\n||1.2.3.4^\n@@||malware.example/safe^";
        var set = FilterSet.FromLists([new ListText(urlhaus, BlocksPages: true)]);
        Assert.True(PageBlocked(set, "https://malware.example/payload.exe"));
        Assert.True(PageBlocked(set, "http://1.2.3.4/x"));
        Assert.True(Blocked(set, "https://malware.example/x.js"));
        Assert.False(PageBlocked(set, "https://example.com/"));
        // The same rules in an ordinary list: what pages load, not the pages.
        Assert.False(PageBlocked(Lists(urlhaus), "https://malware.example/payload.exe"));
        Assert.True(FilterLists.Known.Single(l => l.Id == "urlhaus").BlocksPages);
        Assert.False(FilterLists.Known.Single(l => l.Id == "easylist").BlocksPages);
    }

    [Fact]
    public void The_page_shown_in_a_blocked_pages_place_escapes_what_it_shows()
    {
        var html = BlockedPage.Html("https://evil.example/\"><script>alert(1)</script>", "||evil.example^$doc,domain=<b>");
        Assert.DoesNotContain("<script>alert", html);
        Assert.DoesNotContain("<b>", html);
        Assert.Contains("evil.example", html);
        Assert.Contains("Open it anyway", html);
        // Only a web address is offered as the way on.
        Assert.DoesNotContain("Open it anyway", BlockedPage.Html("javascript:alert(1)", "x"));
    }

    [Fact]
    public void Popunder_rules_name_where_the_page_itself_is_sent()
    {
        var set = Lists("||ads.example^$popunder\n||ads2.example^$popup");
        Assert.Equal(0, set.Stats.Unsupported);
        const string page = "https://movies.example/watch";
        Assert.True(Blocked(set, "https://ads.example/go", page, ResourceType.Popunder));
        Assert.False(Blocked(set, "https://ads2.example/go", page, ResourceType.Popunder));
        Assert.False(Blocked(set, "https://ads.example/go", page, ResourceType.Popup));
        Assert.False(Blocked(set, "https://ads.example/x.js", page, ResourceType.Script));
    }

    static bool BlockedBy(FilterSet set, string url, string page, string method, ResourceType type = ResourceType.XmlHttpRequest) =>
        set.Network.Match(Request.Create(url, page, type, method)).Blocked;

    [Fact]
    public void To_denyallow_method_and_strict_party_narrow_a_rule()
    {
        var set = Lists("""
            *$script,to=ads.example|~safe.ads.example,domain=news.example
            ||cdn.example^$denyallow=fonts.cdn.example|img.cdn.example,domain=blog.example
            ||api.example/log$method=post|put
            ||api.example/read$method=~get
            ||static.example^$strict3p,domain=static.example|www.static.example
            ||self.example/track$strict1p
            """);
        Assert.Equal(0, set.Stats.Unsupported);
        const string news = "https://news.example/", blog = "https://blog.example/";
        Assert.True(Blocked(set, "https://ads.example/a.js", news));
        Assert.True(Blocked(set, "https://x.ads.example/a.js", news));
        Assert.False(Blocked(set, "https://safe.ads.example/a.js", news));
        Assert.False(Blocked(set, "https://other.example/a.js", news));
        Assert.False(Blocked(set, "https://ads.example/a.js", blog));

        Assert.True(Blocked(set, "https://cdn.example/x.js", blog));
        Assert.False(Blocked(set, "https://fonts.cdn.example/f.css", blog));

        Assert.True(BlockedBy(set, "https://api.example/log", news, "POST"));
        Assert.True(BlockedBy(set, "https://api.example/log", news, "put"));
        Assert.False(BlockedBy(set, "https://api.example/log", news, "GET"));
        Assert.False(BlockedBy(set, "https://api.example/read", news, "GET"));
        Assert.True(BlockedBy(set, "https://api.example/read", news, "DELETE"));

        // Same site, other host: strict3p sees it as third-party; the same host isn't.
        Assert.True(Blocked(set, "https://static.example/a.js", "https://www.static.example/"));
        Assert.False(Blocked(set, "https://static.example/a.js", "https://static.example/"));
        Assert.True(Blocked(set, "https://self.example/track", "https://self.example/"));
        Assert.False(Blocked(set, "https://self.example/track", "https://www.self.example/"));
    }

    [Fact]
    public void Redirect_rules_hand_over_a_stand_in_for_what_is_blocked()
    {
        var set = Lists("""
            ||imasdk.example/ima3.js$script,redirect=google-ima.js
            ||pagead.example^$script,redirect-rule=noopjs:100
            ||pagead.example^$script,domain=video.example
            ||pixel.example/p.gif$image,redirect=1x1.gif
            ||unknown.example^$redirect=no-such-stand-in.js
            @@||imasdk.example^$redirect
            """);
        Assert.Equal(1, set.Stats.Unsupported); // the unknown stand-in
        const string page = "https://video.example/watch";
        string? StandInFor(string url, ResourceType type)
        {
            var request = Request.Create(url, page, type);
            return set.Network.RedirectFor(request, set.Network.Match(request));
        }
        Assert.Equal("google-ima.js", StandInFor("https://imasdk.example/ima3.js", ResourceType.Script));
        Assert.Equal("noopjs", StandInFor("https://pagead.example/show_ads.js", ResourceType.Script));
        Assert.Equal("1x1.gif", StandInFor("https://pixel.example/p.gif", ResourceType.Image));
        // Blocked by another rule first (EasyList's own for the host): the stand-in all the same.
        var both = Lists("||imasdk.example^\n||imasdk.example/ima3.js$script,redirect=google-ima.js");
        var req = Request.Create("https://imasdk.example/ima3.js", page, ResourceType.Script);
        Assert.Equal("google-ima.js", both.Network.RedirectFor(req, both.Network.Match(req)));
        // A redirect-rule alone blocks nothing.
        Assert.False(Blocked(set, "https://pagead.example/show_ads.js", "https://other.example/"));
        Assert.All(new[] { "google-ima.js", "noopjs", "1x1.gif", "noopmp3-0.1s", "noop-1s.mp4", "nooptext", "noopframe", "32x32.png",
                           "googletagservices_gpt.js", "googletagmanager_gtm.js", "googlesyndication_adsbygoogle.js", "fingerprint2.js" },
            name => Assert.NotNull(StandIns.For(name)));
        Assert.Equal("image/gif", StandIns.For("1x1.gif")!.ContentType);
        Assert.StartsWith("text/javascript", StandIns.For("google-ima.js")!.ContentType);
        Assert.True(StandIns.For("noop-1s.mp4")!.Body.Length > 500);
    }

    [Fact]
    public void Csp_rules_give_pages_a_policy()
    {
        var set = Lists("""
            ||stream.example^$csp=script-src 'self' 'unsafe-inline'
            ||stream.example^$csp=worker-src 'none'
            @@||stream.example/embed^$csp=worker-src 'none'
            @@||clean.stream.example^$csp
            """);
        Assert.Equal(0, set.Stats.Unsupported);
        Assert.Equal(0, set.Stats.NetworkRules);
        Assert.Equal("script-src 'self' 'unsafe-inline'; worker-src 'none'", set.Csp.For("https://stream.example/watch"));
        Assert.Equal("script-src 'self' 'unsafe-inline'", set.Csp.For("https://stream.example/embed/1"));
        Assert.Null(set.Csp.For("https://clean.stream.example/"));
        Assert.Null(set.Csp.For("https://other.example/"));
        Assert.False(PageBlocked(set, "https://stream.example/watch"));
    }

    [Fact]
    public void Urlskip_and_uritransform_from_ublocks_lists_skip_tracking_redirects()
    {
        const string rules = """
            ||track.example/click?*url=$doc,urlskip=?url
            ||go.example/r/$doc,urlskip=?u -base64
            ||out.example^$doc,urlskip=/\/to\/(.+)$/ -uricomponent +https
            /dp/*/ref=$doc,uritransform=/\/ref=[^\/?#]+//,domain=shop.example
            """;
        var trusted = FilterSet.FromLists([(rules, true)]);
        Assert.Equal(0, trusted.Stats.Unsupported);
        Assert.Equal("https://shop.example/item?id=1",
            trusted.Links.Skip("https://track.example/click?campaign=9&url=https%3A%2F%2Fshop.example%2Fitem%3Fid%3D1"));
        Assert.Equal("https://news.example/story",
            trusted.Links.Skip("https://go.example/r/?u=" + Convert.ToBase64String("https://news.example/story"u8.ToArray())));
        Assert.Equal("https://blog.example/post", trusted.Links.Skip("https://out.example/to/blog.example%2Fpost"));
        Assert.Equal("https://shop.example/dp/B0001", trusted.Links.Skip("https://shop.example/dp/B0001/ref=sr_1_1"));
        Assert.Null(trusted.Links.Skip("https://shop.example/dp/B0001"));
        // Not a web address: never.
        Assert.Null(trusted.Links.Skip("https://track.example/click?url=javascript:alert(1)"));
        // Nor do these rules block the tracker's page.
        Assert.False(PageBlocked(trusted, "https://track.example/click?url=x"));
        // From any other list: skipped.
        Assert.Equal(4, FilterSet.FromLists([(rules, false)]).Stats.Unsupported);
    }

    [Fact]
    public void Host_rule_is_filed_by_host()
    {
        var set = Lists("||ads.example.com^");
        Assert.Equal(1, set.Stats.NetworkRules);
        Assert.Equal(0, set.Network.UntokenizedRuleCount);
    }

    [Fact]
    public void Path_patterns_wildcards_and_separators()
    {
        var set = Lists("""
            /banner/*/ad_
            ||cdn.example.com/ads/
            &ad_type=
            |https://tracker.
            .gif^stats|
            """);
        Assert.True(Blocked(set, "https://x.com/banner/300x250/ad_1.png"));
        Assert.False(Blocked(set, "https://x.com/banner/ad_1.png"));
        Assert.True(Blocked(set, "https://cdn.example.com/ads/a.js"));
        Assert.False(Blocked(set, "https://cdn.example.com/assets/a.js"));
        Assert.True(Blocked(set, "https://x.com/p?id=1&ad_type=video"));
        Assert.True(Blocked(set, "https://tracker.io/p"));
        Assert.False(Blocked(set, "http://tracker.io/p"));
        Assert.True(Blocked(set, "https://x.com/a.gif?stats"));
        Assert.False(Blocked(set, "https://x.com/a.gif?stats=1"));
    }

    [Fact]
    public void Separator_matches_end_of_url()
    {
        var set = Lists("||example.org/pixel^");
        Assert.True(Blocked(set, "https://example.org/pixel"));
        Assert.True(Blocked(set, "https://example.org/pixel?x"));
        Assert.False(Blocked(set, "https://example.org/pixels"));
    }

    [Fact]
    public void Matching_ignores_case()
    {
        var set = Lists("||Tracker.Example^");
        Assert.True(Blocked(set, "https://TRACKER.example/a"));
    }

    [Fact]
    public void Exceptions_allow_and_important_beats_them()
    {
        var set = Lists("""
            ||ads.example^
            @@||ads.example/allowed/
            ||evil.example^$important
            @@||evil.example^
            """);
        Assert.True(Blocked(set, "https://ads.example/a.js"));
        Assert.False(Blocked(set, "https://ads.example/allowed/a.js"));
        Assert.True(Blocked(set, "https://evil.example/a.js"));
    }

    [Fact]
    public void Third_party_option()
    {
        var set = Lists("||widgets.example^$third-party");
        Assert.True(Blocked(set, "https://widgets.example/w.js", page: "https://blog.other/"));
        Assert.False(Blocked(set, "https://widgets.example/w.js", page: "https://www.widgets.example/"));
    }

    [Fact]
    public void First_party_short_forms()
    {
        var set = Lists("/analytics.js$1p");
        Assert.True(Blocked(set, "https://shop.example/analytics.js", page: "https://shop.example/"));
        Assert.False(Blocked(set, "https://cdn.other/analytics.js", page: "https://shop.example/"));
    }

    [Fact]
    public void Shared_suffixes_count_as_separate_sites()
    {
        Assert.Equal("bbc.co.uk", Domains.Site("news.bbc.co.uk"));
        Assert.Equal("example.com", Domains.Site("a.b.example.com"));
        Assert.True(Domains.IsThirdParty("alice.github.io", "bob.github.io"));
        Assert.False(Domains.IsThirdParty("static.bbc.co.uk", "www.bbc.co.uk"));
    }

    [Fact]
    public void Resource_types_and_negated_types()
    {
        var set = Lists("""
            ||img.example^$image
            ||noscript.example^$~script
            """);
        Assert.True(Blocked(set, "https://img.example/a.png", type: ResourceType.Image));
        Assert.False(Blocked(set, "https://img.example/a.js", type: ResourceType.Script));
        Assert.False(Blocked(set, "https://noscript.example/a.js", type: ResourceType.Script));
        Assert.True(Blocked(set, "https://noscript.example/a.png", type: ResourceType.Image));
    }

    [Fact]
    public void Rules_never_block_the_page_itself()
    {
        var set = Lists("||ads.example^");
        Assert.False(Blocked(set, "https://ads.example/", page: null!, type: ResourceType.Document));
    }

    [Fact]
    public void Domain_option_includes_and_excludes_pages()
    {
        var set = Lists("""
            /promo.js$domain=shop.example|~deals.shop.example
            /tag.js$domain=news.*
            """);
        Assert.True(Blocked(set, "https://cdn.x/promo.js", page: "https://www.shop.example/"));
        Assert.False(Blocked(set, "https://cdn.x/promo.js", page: "https://deals.shop.example/"));
        Assert.False(Blocked(set, "https://cdn.x/promo.js", page: "https://other.example/"));
        Assert.True(Blocked(set, "https://cdn.x/tag.js", page: "https://www.news.co.uk/"));
        Assert.False(Blocked(set, "https://cdn.x/tag.js", page: "https://newsy.com/"));
    }

    /// A "/" at each end doesn't make a regex of a rule whose options end in one.
    [Theory]
    [InlineData("/theme/002/js/application.js?2.0|$script,1p,replace=/video\\.maxPop/0/")]
    [InlineData("/^https:\\/\\/[a-z]{3,4}\\.com\\/loader\\.js$/$script,3p,match-case,header=etag:/^W\\/x$/")]
    [InlineData("/^https?:\\/\\/[a-z]{8,15}\\.com\\/$/$xhr,3p,to=com,method=head,header=x:/Id/")]
    public void Options_ending_in_a_regex_are_still_options(string rule) =>
        Assert.Equal(FilterParser.LineKind.Unsupported, FilterParser.ParseLine(rule).Kind);

    [Theory]
    [InlineData("/ads\\.js$/", null)]
    [InlineData("/ads\\.js$|banner\\.js$/", null)]
    [InlineData("/ads\\.js$/$script", ResourceType.Script)]
    public void A_regex_keeps_a_dollar_of_its_own(string rule, ResourceType? types)
    {
        var parsed = FilterParser.ParseLine(rule);
        Assert.Equal(FilterParser.LineKind.Network, parsed.Kind);
        Assert.True(parsed.Network!.Pattern.IsRegex);
        Assert.Equal(types ?? ResourceType.AllSubresources, parsed.Network.Types);
        Assert.True(parsed.Network.Pattern.Matches(Request.Create("https://x.example/ads.js", "https://x.example/", ResourceType.Script)));
    }

    [Fact]
    public void Regex_rules()
    {
        var set = Lists(@"/^https:\/\/[a-z]+\.example\/\d{3,}\.js/");
        Assert.True(Blocked(set, "https://abc.example/1234.js"));
        Assert.False(Blocked(set, "https://abc.example/12.js"));
    }

    [Fact]
    public void Badfilter_cancels_a_rule_from_another_list()
    {
        var set = FilterSet.FromLists(["||cdn.example^$script", "||cdn.example^$script,badfilter"]);
        Assert.False(Blocked(set, "https://cdn.example/a.js"));
        Assert.Equal(1, set.Stats.Badfiltered);
    }

    [Fact]
    public void Hosts_file_lines()
    {
        var set = Lists("""
            # comment
            127.0.0.1 localhost
            0.0.0.0 tracker.example # trailing comment
            """);
        Assert.True(Blocked(set, "https://tracker.example/x"));
        Assert.Equal(1, set.Stats.NetworkRules);
    }

    [Fact]
    public void Plain_host_blocks_are_kept_as_names_and_still_obey_exceptions()
    {
        var set = Lists("""
            ||tracker.example^
            ||ads.example^$script
            @@||ok.tracker.example^
            """);
        Assert.Equal(1, set.Network.BlockedHostCount);
        Assert.True(Blocked(set, "https://cdn.tracker.example/a.gif", type: ResourceType.Image));
        Assert.False(Blocked(set, "https://ok.tracker.example/a.gif", type: ResourceType.Image));
        Assert.False(Blocked(set, "https://tracker.example.org/a.gif", type: ResourceType.Image));
        Assert.True(Blocked(set, "https://ads.example/a.js", type: ResourceType.Script));
        Assert.Equal("||tracker.example^",
            set.Network.Match(Request.Create("https://tracker.example/x", "https://page.example/", ResourceType.Image)).Rule!.Text);
    }

    [Fact]
    public void Unsupported_rules_are_skipped_and_counted()
    {
        var set = Lists("""
            ||ads.example^$redirect=no-such-stand-in.js
            ||pop.example^$header=via:/1\.1\s+google/
            ||x.example^$replace=/ads/x/
            example.com##+js(multiup)
            example.com##^script:has-text(ads)
            example.com#?#div:matches-prop(adsEnabled)
            example.com##.box:style(display: none)
            example.com$$script[tag-content="ad"]
            ||ok.example^
            """);
        Assert.Equal(8, set.Stats.Unsupported);
        Assert.Equal(1, set.Stats.NetworkRules);
        Assert.False(Blocked(set, "https://ads.example/a.js"));
    }

    [Fact]
    public void Document_exceptions_turn_blocking_off_for_a_page()
    {
        var set = Lists("""
            @@||trusted.example^$document
            @@||shop.example^$generichide
            """);
        Assert.Equal(PageExemption.Document, set.Network.ExemptionsFor("https://www.trusted.example/a"));
        Assert.Equal(PageExemption.GenericHide, set.Network.ExemptionsFor("https://shop.example/"));
        Assert.Equal(PageExemption.None, set.Network.ExemptionsFor("https://other.example/"));
    }

    [Fact]
    public void Preprocessor_keeps_chromium_branches()
    {
        var set = Lists("""
            !#if env_firefox
            ||firefox-only.example^
            !#else
            ||not-firefox.example^
            !#endif
            !#if env_chromium && !env_mobile
            ||chromium-desktop.example^
            !#endif
            """);
        Assert.False(Blocked(set, "https://firefox-only.example/"));
        Assert.True(Blocked(set, "https://not-firefox.example/"));
        Assert.True(Blocked(set, "https://chromium-desktop.example/"));
    }

    [Fact]
    public void Real_easylist_lines_parse()
    {
        var set = Lists("""
            [Adblock Plus 2.0]
            ! Title: EasyList
            &adbannerid=
            -ad-banner.
            ||adzerk.net^$third-party
            ||googletagservices.com/tag/js/gpt.js$script,domain=~example.com
            @@||google.com/recaptcha/$script,subdocument
            ##.adsbygoogle
            ~wikipedia.org##.banner-ad
            reddit.com##.promotedlink
            """);
        Assert.Equal(0, set.Stats.Unsupported);
        Assert.Equal(5, set.Stats.NetworkRules);
        Assert.Equal(3, set.Stats.CosmeticRules);
        Assert.True(Blocked(set, "https://site.example/img/top-ad-banner.png", type: ResourceType.Image));
        Assert.True(Blocked(set, "https://static.adzerk.net/ados.js", page: "https://site.example/"));
        Assert.True(Blocked(set, "https://www.googletagservices.com/tag/js/gpt.js"));
        Assert.False(Blocked(set, "https://www.googletagservices.com/tag/js/gpt.js", page: "https://example.com/"));
    }

    // Regex rules are first checked for text they can't match without (see
    // UrlPattern.RequiredText): these hold that check to never turn a match away.

    [Theory]
    [InlineData(@"/^https?:\/\/.*\/easylist\/[0-9]{5}/", "https://cdn.example/a/easylist/12345.js", true)]
    [InlineData(@"/^https?:\/\/.*\/easylist\/[0-9]{5}/", "https://cdn.example/a/easylis/12345.js", false)]
    [InlineData(@"/(https?:\/\/)104\.154\..{10,}/", "http://104.154.1.2/abcdefghijkl", true)]
    [InlineData(@"/^https?:\/\/(?:www\.adsite\.net|cj\.other\.com)\/links(?:-t)?\/\d+\//", "https://cj.other.com/links-t/12/x", true)]
    [InlineData(@"/^https?:\/\/(?:www\.adsite\.net|cj\.other\.com)\/links(?:-t)?\/\d+\//", "https://www.adsite.net/links/9/x", true)]
    [InlineData(@"/^https?:\/\/(?:www\.adsite\.net|cj\.other\.com)\/links(?:-t)?\/\d+\//", "https://www.adsite.net/link/9/x", false)]
    // Top-level alternation: neither side's text is required.
    [InlineData(@"/banner123|promo456/", "https://site.example/promo456.js", true)]
    // Optional and repeated characters, and classes, aren't required text.
    [InlineData(@"/adverts?\/serve/", "https://site.example/advert/serve.js", true)]
    [InlineData(@"/ad-boxx*\.js/", "https://site.example/ad-box.js", true)]
    [InlineData(@"/track{1,3}er\.js/", "https://site.example/trackkker.js", true)]
    [InlineData(@"/pix[el]+\.gif/", "https://site.example/pixel.gif", true)]
    [InlineData(@"/[\]]abc[^x]def/", "https://site.example/]abcydef", true)]
    public void Regex_rules_match_as_before(string rule, string url, bool blocked)
    {
        var set = Lists(rule);
        Assert.Equal(blocked, Blocked(set, url, page: "https://page.example/", type: ResourceType.Script));
    }

    [Fact]
    public void Untokenized_rules_limited_to_sites_apply_on_those_sites_only()
    {
        // No token to file them by: filed instead by the sites they're for.
        var set = Lists("*$script,3p,domain=pirate.example|other.example\n*$image,domain=pics.*");
        Assert.Equal(2, set.Network.UntokenizedRuleCount);
        Assert.True(Blocked(set, "https://cdn.example/x.js", page: "https://pirate.example/"));
        Assert.True(Blocked(set, "https://cdn.example/x.js", page: "https://www.pirate.example/"));
        Assert.False(Blocked(set, "https://cdn.example/x.js", page: "https://news.example/"));
        Assert.False(Blocked(set, "https://cdn.example/x.png", page: "https://pirate.example/", type: ResourceType.Image));
        Assert.True(Blocked(set, "https://cdn.example/x.png", page: "https://pics.co.uk/", type: ResourceType.Image));
        Assert.False(Blocked(set, "https://cdn.example/x.png", page: "https://news.example/", type: ResourceType.Image));
    }

    [Fact]
    public void Untokenized_rules_limited_to_kinds_apply_to_those_kinds_only()
    {
        var set = Lists("*$ping\n*$websocket,domain=~safe.example");
        Assert.True(Blocked(set, "https://t.example/p", type: ResourceType.Ping));
        Assert.False(Blocked(set, "https://t.example/p", type: ResourceType.Image));
        Assert.True(Blocked(set, "wss://t.example/s", type: ResourceType.WebSocket));
        Assert.False(Blocked(set, "wss://t.example/s", page: "https://safe.example/", type: ResourceType.WebSocket));
    }

    [Fact]
    public void A_block_is_the_same_rule_each_time()
    {
        var set = Lists("||tracker.example^");
        var first = set.Network.Match(Request.Create("https://a.tracker.example/x", "https://page.example/", ResourceType.Image)).Rule;
        var again = set.Network.Match(Request.Create("https://b.tracker.example/y", "https://page.example/", ResourceType.Script)).Rule;
        Assert.Equal("||tracker.example^", first!.Text);
        Assert.Same(first, again);
    }
}
