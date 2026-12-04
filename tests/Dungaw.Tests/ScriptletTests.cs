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
        Assert.Null(ScriptletFilters.Canonical("trusted-click-element"));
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
            example.com##+js(nobab)
            ##+js(set, everywhere, true)
            /regex-domain/##+js(set, x, true)
            example.com#@#+js(nobab)
            """);
        Assert.Equal(4, set.Stats.Unsupported);
        Assert.Equal(0, set.Stats.ScriptletRules);
        Assert.True(set.Scriptlets.IsEmpty);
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
