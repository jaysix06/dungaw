using Dungaw.Shield;

namespace Dungaw.Tests;

public class CosmeticTests
{
    static CosmeticFilters Filters(string text) => FilterSet.FromLists([text]).Cosmetic;

    [Fact]
    public void Generic_rules_apply_everywhere()
    {
        var css = Filters("##.adsbygoogle").CssFor("any.example");
        Assert.Contains(".adsbygoogle{display:none!important}", css);
    }

    [Fact]
    public void Specific_rules_apply_to_their_site_and_subdomains()
    {
        var filters = Filters("reddit.com##.promotedlink");
        Assert.Contains(".promotedlink", filters.CssFor("old.reddit.com"));
        Assert.DoesNotContain(".promotedlink", filters.CssFor("example.com"));
    }

    [Fact]
    public void Excluded_domains_and_exceptions()
    {
        var filters = Filters("""
            ~wikipedia.org##.banner-ad
            ##.sponsor
            example.com#@#.sponsor
            news.example,~live.news.example##.popup
            """);
        Assert.DoesNotContain(".banner-ad", filters.CssFor("en.wikipedia.org"));
        Assert.Contains(".banner-ad", filters.CssFor("other.example"));
        Assert.DoesNotContain(".sponsor", filters.CssFor("www.example.com"));
        Assert.Contains(".sponsor", filters.CssFor("other.example"));
        Assert.Contains(".popup", filters.CssFor("www.news.example"));
        Assert.DoesNotContain(".popup", filters.CssFor("live.news.example"));
    }

    [Fact]
    public void Generic_exception_removes_a_selector_everywhere()
    {
        var filters = Filters("""
            ##.ad
            #@#.ad
            """);
        Assert.DoesNotContain(".ad{", filters.CssFor("any.example"));
    }

    [Fact]
    public void Entity_domains()
    {
        var filters = Filters("google.*##.commercial-unit");
        Assert.Contains(".commercial-unit", filters.CssFor("www.google.co.uk"));
        Assert.Contains(".commercial-unit", filters.CssFor("www.google.com"));
        Assert.DoesNotContain(".commercial-unit", filters.CssFor("google.example.com"));
    }

    [Fact]
    public void Page_exemptions()
    {
        var filters = Filters("""
            ##.generic
            site.example##.specific
            """);
        Assert.Equal("", filters.CssFor("site.example", PageExemption.ElemHide));
        var noGeneric = filters.CssFor("site.example", PageExemption.GenericHide);
        Assert.DoesNotContain(".generic", noGeneric);
        Assert.Contains(".specific", noGeneric);
        var noSpecific = filters.CssFor("site.example", PageExemption.SpecificHide);
        Assert.Contains(".generic", noSpecific);
        Assert.DoesNotContain(".specific", noSpecific);
    }

    [Fact]
    public void Page_plan_splits_shared_and_site_rules()
    {
        var filters = Filters("""
            ##.sponsor
            ~wikipedia.org##.banner-ad
            example.com#@#.sponsor
            example.com##.cookie-wall
            """);
        Assert.Equal(".sponsor,.banner-ad{display:none!important}\n", filters.SharedCss());

        var plan = filters.PlanFor("www.example.com");
        Assert.Contains(".cookie-wall{", plan.SpecificCss);
        Assert.Equal(new[] { ".sponsor" }, plan.RemoveFromShared);
        Assert.False(plan.NoShared);

        Assert.Equal(new[] { ".banner-ad" }, filters.PlanFor("en.wikipedia.org").RemoveFromShared);
        Assert.True(filters.PlanFor("x.example", PageExemption.GenericHide).NoShared);
    }

    [Fact]
    public void Native_has_is_kept()
    {
        var css = Filters("example.com##div:has(> .ad)").CssFor("example.com");
        Assert.Contains("div:has(> .ad){display:none!important}", css);
    }

    /// A selector the engine may not understand has a rule of its own, so it can't
    /// take the plain ones down with it.
    [Fact]
    public void Plain_selectors_share_rules_in_the_shared_sheet()
    {
        var css = Filters("""
            ##.ad
            ##div:has(> .x)
            ##.ad .inner
            ###banner
            ##.w-1\/2
            ##.1st
            """).SharedCss();
        var rules = css.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(r => r[..r.IndexOf('{')]);
        Assert.Equal([".ad,#banner", "div:has(> .x)", ".ad .inner", @".w-1\/2", ".1st"], rules);
    }

    [Theory]
    [InlineData(".ad", true)]
    [InlineData("#ad_top-1", true)]
    [InlineData(".-ad", true)]
    [InlineData("._x", true)]
    [InlineData(".", false)]
    [InlineData(".-", false)]
    [InlineData(".1ad", false)]
    [InlineData(".-1", false)]
    [InlineData("#1ad", false)]
    [InlineData(".a.b", false)]
    [InlineData(".a:hover", false)]
    [InlineData("ad", false)]
    [InlineData(".é", false)]
    public void Plain_selectors(string selector, bool plain) => Assert.Equal(plain, CosmeticFilters.IsPlain(selector));

    [Fact]
    public void Lists_read_side_by_side_keep_their_order()
    {
        var lists = Enumerable.Range(0, 40).Select(i => $"##.a{i}\n##.b{i}").ToList();
        var expected = string.Join(',', Enumerable.Range(0, 40).SelectMany(i => new[] { $".a{i}", $".b{i}" }));
        Assert.Equal(expected + "{display:none!important}\n", FilterSet.FromLists(lists).Cosmetic.SharedCss());
    }
}
