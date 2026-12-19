using Dungaw.Shield;

namespace Dungaw.Tests;

public class QueryCleanerTests
{
    static QueryCleaner Cleaner(string text) => FilterSet.FromLists([text]).Query;

    [Fact]
    public void Named_parameters_are_taken_out_and_the_rest_kept()
    {
        var cleaner = Cleaner("""
            $removeparam=utm_source
            $removeparam=fbclid
            """);
        Assert.Equal("https://shop.example/item?id=4#reviews",
            cleaner.Clean("https://shop.example/item?utm_source=news&id=4&fbclid=abc#reviews"));
        Assert.Equal("https://shop.example/item", cleaner.Clean("https://shop.example/item?fbclid=abc"));
        Assert.Null(cleaner.Clean("https://shop.example/item?id=4"));
        Assert.Null(cleaner.Clean("https://shop.example/item"));
    }

    [Fact]
    public void A_regex_matches_name_and_value()
    {
        var cleaner = Cleaner("$removeparam=/^utm_/");
        Assert.Equal("https://a.example/?q=1", cleaner.Clean("https://a.example/?utm_medium=x&q=1&utm_campaign=y"));
    }

    [Fact]
    public void Rules_for_one_site_leave_other_sites_alone()
    {
        var cleaner = Cleaner("||msn.com^$doc,removeparam=ocid");
        Assert.Equal("https://www.msn.com/news", cleaner.Clean("https://www.msn.com/news?ocid=hp"));
        Assert.Null(cleaner.Clean("https://other.example/?ocid=hp"));
    }

    [Fact]
    public void Exceptions_keep_a_parameter_or_every_one()
    {
        var cleaner = Cleaner("""
            $removeparam=utm_source
            $removeparam=ref
            @@||keep.example^$removeparam=utm_source
            @@||all.example^$removeparam
            """);
        Assert.Equal("https://keep.example/?utm_source=x", cleaner.Clean("https://keep.example/?utm_source=x&ref=y"));
        Assert.Null(cleaner.Clean("https://all.example/?utm_source=x&ref=y"));
    }

    [Fact]
    public void An_empty_removeparam_takes_every_parameter()
    {
        var cleaner = Cleaner("||tracker-links.example^$removeparam");
        Assert.Equal("https://tracker-links.example/go", cleaner.Clean("https://tracker-links.example/go?a=1&b=2"));
    }

    [Fact]
    public void Rules_naming_kinds_of_request_clean_those_requests()
    {
        var set = FilterSet.FromLists(["""
            ||api.example^$xhr,removeparam=ad_config_id
            $removeparam=~keep
            ||x.example^$removeparam=t,to=twitter.com
            $removeparam=gclid
            """]);
        Assert.Equal(1, set.Stats.Unsupported); // ~keep: keep only one
        Assert.Equal(3, set.Stats.CleaningRules);
        Assert.Equal(0, set.Stats.NetworkRules);
        const string page = "https://news.example/";
        // An XHR to the API: cleaned; the same address as a page, or as a script: left alone.
        Assert.Equal("https://api.example/v1?x=1", set.Query.Clean("https://api.example/v1?x=1&ad_config_id=7", page, ResourceType.XmlHttpRequest));
        Assert.Null(set.Query.Clean("https://api.example/v1?x=1&ad_config_id=7", page, ResourceType.Script));
        Assert.Null(set.Query.Clean("https://api.example/v1?x=1&ad_config_id=7"));
        // A rule with no type still cleans only the page's own address.
        Assert.Equal("https://shop.example/", set.Query.Clean("https://shop.example/?gclid=abc"));
        Assert.Null(set.Query.Clean("https://shop.example/a.js?gclid=abc", page, ResourceType.Script));
    }

    [Fact]
    public void Badfilter_cancels_a_cleaning_rule()
    {
        var cleaner = Cleaner("""
            $removeparam=ref
            $removeparam=ref,badfilter
            """);
        Assert.Null(cleaner.Clean("https://a.example/?ref=x"));
    }

    [Fact]
    public void Removeparam_never_blocks_a_request()
    {
        var set = FilterSet.FromLists(["||msn.com^$removeparam=ocid"]);
        Assert.False(set.Network.Match(Request.Create("https://www.msn.com/a.js?ocid=1", "https://www.msn.com/", ResourceType.Script)).Blocked);
    }
}
