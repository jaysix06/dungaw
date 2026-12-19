using Dungaw.Shield;

namespace Dungaw.Tests;

public class ScriptletTests
{
    static FilterSet Lists(string text) => FilterSet.FromLists([text]);

    static List<string> CallsFor(FilterSet set, string host, PageExemption exemption = PageExemption.None) =>
        set.Scriptlets.For(host, exemption).Select(c => string.Join('|', c.Args.Prepend(c.Name))).ToList();

    [Fact]
    public void Arguments_are_split_on_commas_with_quotes_and_escapes()
    {
        Assert.True(ScriptletFilters.TryParse("+js(set, a.b, 'x, y')", out var name, out var args));
        Assert.Equal("set", name);
        Assert.Equal(["a.b", "x, y"], args);

        Assert.True(ScriptletFilters.TryParse(@"+js(nostif, a\,b, 500)", out _, out args));
        Assert.Equal(["a,b", "500"], args);

        Assert.True(ScriptletFilters.TryParse("+js(set, x, '')", out _, out args));
        Assert.Equal(["x", ""], args);

        Assert.True(ScriptletFilters.TryParse("+js()", out name, out args));
        Assert.Equal("", name);
        Assert.Empty(args);
    }

    [Fact]
    public void Short_names_and_js_suffixes_mean_the_same_scriptlet()
    {
        Assert.Equal("abort-current-script", ScriptletFilters.Canonical("acs"));
        Assert.Equal("abort-current-script", ScriptletFilters.Canonical("acis.js"));
        Assert.Equal("set-constant", ScriptletFilters.Canonical("set"));
        Assert.Equal("no-setTimeout-if", ScriptletFilters.Canonical("nostif"));
        Assert.Null(ScriptletFilters.Canonical("multiup"));
    }

    [Fact]
    public void Scriptlets_run_on_their_sites_and_subdomains_only()
    {
        var set = Lists("""
            example.com##+js(set, adsEnabled, false)
            other.example##+js(aopr, detector)
            """);
        Assert.Equal(["set-constant|adsEnabled|false"], CallsFor(set, "www.example.com"));
        Assert.Equal(["abort-on-property-read|detector"], CallsFor(set, "other.example"));
        Assert.Empty(CallsFor(set, "unrelated.example"));
        Assert.Equal(2, set.Stats.ScriptletRules);
    }

    [Fact]
    public void Excluded_subdomains_and_entity_domains()
    {
        var set = Lists("""
            news.example,~live.news.example##+js(nowoif)
            streamsite.*##+js(acs, document.write, popunder)
            """);
        Assert.Single(CallsFor(set, "news.example"));
        Assert.Empty(CallsFor(set, "live.news.example"));
        Assert.Equal(["abort-current-script|document.write|popunder"], CallsFor(set, "streamsite.co.uk"));
    }

    [Fact]
    public void Exceptions_turn_one_scriptlet_or_all_of_them_off()
    {
        var set = Lists("""
            example.com##+js(acs, document.write, ads)
            example.com##+js(set, x, true)
            shop.example.com#@#+js(abort-current-script, document.write, ads)
            example.com##+js(nostif, ads)
            off.example.com#@#+js()
            """);
        Assert.Equal(3, CallsFor(set, "example.com").Count);
        Assert.Equal(["set-constant|x|true", "no-setTimeout-if|ads"], CallsFor(set, "shop.example.com"));
        Assert.Empty(CallsFor(set, "off.example.com"));
    }

    [Fact]
    public void The_same_scriptlet_from_two_lists_runs_once()
    {
        var set = FilterSet.FromLists(["example.com##+js(set, x, true)", "example.com##+js(set, x, true)"]);
        Assert.Single(CallsFor(set, "example.com"));
    }

    [Fact]
    public void Page_exceptions_that_turn_hiding_off_turn_scriptlets_off()
    {
        var set = Lists("example.com##+js(set, x, true)");
        Assert.Empty(CallsFor(set, "example.com", PageExemption.ElemHide));
        Assert.Empty(CallsFor(set, "example.com", PageExemption.SpecificHide));
        Assert.Single(CallsFor(set, "example.com", PageExemption.GenericHide));
    }

    [Fact]
    public void Scriptlets_the_library_has_not_got_are_skipped_and_counted()
    {
        var set = Lists("""
            example.com##+js(trusted-click-element, button)
            example.com##+js(multiup)
            ##+js(set, everywhere, true)
            /regex-domain/##+js(set, x, true)
            example.com#@#+js(multiup)
            """);
        Assert.Equal(4, set.Stats.Unsupported);
        Assert.Equal(0, set.Stats.ScriptletRules);
        Assert.True(set.Scriptlets.IsEmpty);
    }

    // uBlock's own YouTube rules, as its quick fixes have them.
    const string UblockYouTube = """
        www.youtube.com##+js(trusted-rpfr, '"adPlacements"', '"no_ads"', player?)
        www.youtube.com##+js(trusted-replace-xhr-response, /"adPlacements.*?("adSlots"|"adBreakHeartbeatParams")/gms, $1, /\/player(?:\?.+)?$/)
        www.youtube.com##+js(trusted-edit-inbound-object, JSON.stringify, 0, [?.attestationRequest][?.context.client.userAgent*="channel"].context.client[?.clientName=="WEB"]+={"clientScreen":"CHANNEL"})
        www.youtube.com##+js(json-prune-fetch-response, adPlacements adSlots playerResponse.adPlacements, , propsToMatch, /\/player(\?|$)/)
        www.youtube.com##+js(rpnt, script, /(^if \(window\.ytcsi)/, (()=>{window.a=1\,2})();$1, sedCount, 1, condition, /ytcsi/)
        www.youtube.com##+js(trusted-prevent-dom-bypass, Node.prototype.appendChild, fetch)
        m.youtube.com##+js(json-edit-fetch-response, ..itemSectionRenderer.contents.*[?.adSlotRenderer], propsToMatch, /get_watch)
        """;

    [Fact]
    public void Ublocks_trusted_youtube_rules_run_from_its_own_lists_on_youtube()
    {
        var set = FilterSet.FromLists([(UblockYouTube, true)]);
        var calls = CallsFor(set, "www.youtube.com");
        Assert.Equal(6, calls.Count);
        Assert.Contains("trusted-replace-fetch-response|\"adPlacements\"|\"no_ads\"|player?", calls);
        // The query keeps its commas and quotes, and the code its escaped comma, as uBlock reads them.
        Assert.Contains("trusted-edit-inbound-object|JSON.stringify|0|[?.attestationRequest][?.context.client.userAgent*=\"channel\"].context.client[?.clientName==\"WEB\"]+={\"clientScreen\":\"CHANNEL\"}", calls);
        Assert.Contains("replace-node-text|script|/(^if \\(window\\.ytcsi)/|(()=>{window.a=1,2})();$1|sedCount|1|condition|/ytcsi/", calls);
        Assert.Equal(["json-edit-fetch-response|..itemSectionRenderer.contents.*[?.adSlotRenderer]|propsToMatch|/get_watch"],
            CallsFor(set, "m.youtube.com"));
        Assert.Equal(0, set.Stats.Unsupported);
    }

    [Fact]
    public void Trusted_scriptlets_from_any_other_list_are_skipped()
    {
        // The same rules in EasyList, or a list added by address: none of the trusted ones.
        var set = FilterSet.FromLists([(UblockYouTube, false)]);
        Assert.Equal(["json-prune-fetch-response|adPlacements adSlots playerResponse.adPlacements||propsToMatch|/\\/player(\\?|$)/"],
            CallsFor(set, "www.youtube.com"));
        Assert.Equal(5, set.Stats.Unsupported);
        // json-edit-fetch-response isn't a trusted one: from any list it may take things out.
        Assert.Single(CallsFor(set, "m.youtube.com"));
    }

    [Fact]
    public void Trusted_scriptlets_run_wherever_ublocks_own_lists_say()
    {
        const string rules = """
            example.com##+js(trusted-rpfr, a, b)
            example.com##+js(rpnt, script, /x/, alert(1))
            www.youtube.com,news.example##+js(trusted-prevent-dom-bypass, Node.prototype.appendChild, fetch)
            shop.example##+js(trusted-click-element, button.reject)
            shop.example##+js(trusted-set, consent.given, true)
            """;
        var set = FilterSet.FromLists([(rules, true)]);
        Assert.Equal(0, set.Stats.Unsupported);
        Assert.Equal(2, CallsFor(set, "example.com").Count);
        Assert.Single(CallsFor(set, "news.example"));
        Assert.Single(CallsFor(set, "www.youtube.com"));
        Assert.Equal(["trusted-click-element|button.reject", "trusted-set-constant|consent.given|true"], CallsFor(set, "shop.example"));
        // From any other list, none of them.
        var other = FilterSet.FromLists([(rules, false)]);
        Assert.Equal(5, other.Stats.Unsupported);
        Assert.True(other.Scriptlets.IsEmpty);
    }

    [Theory]
    [InlineData("trusted-replace-argument")]
    [InlineData("trusted-click-element")]
    [InlineData("trusted-set")]
    [InlineData("trusted-json-edit")]
    [InlineData("trusted-json-edit-fetch-response")]
    [InlineData("trusted-create-html")]
    [InlineData("trusted-rpnt")]
    public void Trusted_scriptlets_need_trust(string name) =>
        Assert.True(ScriptletFilters.NeedsTrust(ScriptletFilters.Canonical(name)!));

    [Fact]
    public void Only_ublocks_own_lists_are_trusted()
    {
        Assert.Equal(["ublock", "ublock-privacy", "ublock-badware", "ublock-unbreak", "ublock-annoyances"],
            FilterLists.Known.Where(l => l.Trusted).Select(l => l.Id));
        Assert.False(FilterLists.Known.Single(l => l.Id == "urlhaus").Trusted);
        Assert.All(FilterLists.Known.Where(l => l.Trusted), l => Assert.StartsWith("https://ublockorigin.github.io/", l.Url));
        Assert.False(FilterLists.Custom("https://ublockorigin.github.io/uAssets/filters/filters.txt").Trusted);
        Assert.Equal("replace-node-text", ScriptletFilters.Canonical("rpnt"));
        Assert.Equal("trusted-replace-fetch-response", ScriptletFilters.Canonical("trusted-rpfr"));
    }

    [Theory]
    [InlineData("adjust-setTimeout", "nano-setTimeout-booster")]
    [InlineData("adjust-setInterval", "nano-setInterval-booster")]
    [InlineData("popads.net.js", "popads.net")]
    [InlineData("no-requestAnimationFrame-if", "norafif")]
    [InlineData("json-edit", "json-edit")]
    [InlineData("xml-prune.js", "xml-prune")]
    [InlineData("prevent-clipboard-write", "prevent-clipboard-write")]
    public void Ordinary_scriptlets_are_known_by_the_lists_names(string name, string canonical)
    {
        Assert.Equal(canonical, ScriptletFilters.Canonical(name));
        Assert.False(ScriptletFilters.NeedsTrust(canonical));
    }

    [Fact]
    public void Ordinary_scriptlets_run_anywhere_from_any_list()
    {
        var set = FilterSet.FromLists(["""
            example.com##+js(json-edit, ..admiralScriptCode)
            example.com##+js(m3u-prune, ads.example, .m3u8)
            example.com##+js(set-attr, img.lazy, src, [data-src])
            """]);
        Assert.Equal(0, set.Stats.Unsupported);
        Assert.Equal(3, CallsFor(set, "example.com").Count);
    }

    [Fact]
    public void The_library_has_every_scriptlet_the_parser_accepts()
    {
        var library = ScriptletFilters.Library;
        Assert.StartsWith("//", library);
        foreach (var name in ScriptletFilters.Supported)
            Assert.True(library.Contains($"'{name}'(") || library.Contains($"'{name}':"), name);
    }
}
