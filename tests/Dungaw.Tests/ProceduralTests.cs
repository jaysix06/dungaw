using System.Text.Json.Nodes;
using Dungaw.Shield;

namespace Dungaw.Tests;

public class ProceduralTests
{
    static string Steps(string selector) => ProceduralSelector.Compile(selector) ?? "null";

    [Theory]
    [InlineData("div.post:has-text(Sponsored)", """[{"css":"div.post"},{"op":"has-text","arg":"Sponsored"}]""")]
    [InlineData("div.post:-abp-contains(/promoted/i)", """[{"css":"div.post"},{"op":"has-text","arg":"/promoted/i"}]""")]
    [InlineData("span:has-text(Ad):upward(3)", """[{"css":"span"},{"op":"has-text","arg":"Ad"},{"op":"upward","n":3}]""")]
    [InlineData("span:has-text(Ad):upward(article)", """[{"css":"span"},{"op":"has-text","arg":"Ad"},{"op":"upward","sel":"article"}]""")]
    [InlineData(":xpath(//div[@class=\"ad\"])", """[{"css":""},{"op":"xpath","arg":"//div[@class=\"ad\"]"}]""")]
    [InlineData(".banner:remove()", """[{"css":".banner"},{"action":"remove"}]""")]
    [InlineData("body:remove-class(/^noscroll/)", """[{"css":"body"},{"action":"remove-class","arg":"/^noscroll/"}]""")]
    [InlineData("div:has-text(x) > span.y", """[{"css":"div"},{"op":"has-text","arg":"x"},{"spath":"","rest":" > span.y"}]""")]
    [InlineData("div:has-text(x).ad", """[{"css":"div"},{"op":"has-text","arg":"x"},{"spath":".ad","rest":""}]""")]
    [InlineData("div:min-text-length(300)", """[{"css":"div"},{"op":"min-text-length","n":300}]""")]
    [InlineData("div:matches-css(position: fixed)", """[{"css":"div"},{"op":"matches-css","pseudo":null,"prop":"position","value":"fixed"}]""")]
    [InlineData("div:matches-css-before(content: /Ad/)", """[{"css":"div"},{"op":"matches-css","pseudo":"::before","prop":"content","value":"/Ad/"}]""")]
    [InlineData("a:matches-attr(\"href\"=/track/)", """[{"css":"a"},{"op":"matches-attr","name":"href","value":"/track/"}]""")]
    [InlineData("div:watch-attr(class):has-text(Ad)", """[{"css":"div"},{"op":"watch-attr","attrs":["class"]},{"op":"has-text","arg":"Ad"}]""")]
    public void Reads_procedural_selectors_into_steps(string selector, string expected)
    {
        var actual = Steps(selector);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(actual)), actual);
    }

    [Fact]
    public void Nested_selectors_inside_has_and_not()
    {
        var steps = JsonNode.Parse(Steps(".feed > div:has(span:has-text(/promoted/i)):not(:has-text(Keep))"))!.AsArray();
        Assert.Equal(".feed > div", steps[0]!["css"]!.GetValue<string>());
        Assert.Equal("has", steps[1]!["op"]!.GetValue<string>());
        Assert.Equal("""[{"css":"span"},{"op":"has-text","arg":"/promoted/i"}]""", steps[1]!["sel"]!.ToJsonString());
        Assert.Equal("not", steps[2]!["op"]!.GetValue<string>());
        Assert.Equal("""[{"css":""},{"op":"has-text","arg":"Keep"}]""", steps[2]!["sel"]!.ToJsonString());
    }

    [Theory]
    [InlineData("div:style(color: red)")]
    [InlineData("div:matches-prop(adsEnabled)")]
    [InlineData("div:has-text(x):others()")]
    [InlineData(":has-text(x)")]              // nothing to start from
    [InlineData("div:remove():has-text(x)")]  // nothing after an action
    [InlineData("div:has(:remove())")]        // no action inside
    [InlineData("div:upward(0)")]
    [InlineData("div:has-text()")]
    [InlineData("div:has-text(x")]
    public void Refuses_what_it_cannot_run(string selector) => Assert.Null(ProceduralSelector.Compile(selector));

    [Fact]
    public void Native_has_and_not_stay_plain_css()
    {
        Assert.False(ProceduralSelector.LooksProcedural("div:has(> .ad)"));
        Assert.False(ProceduralSelector.LooksProcedural("div:not(.keep)"));
        Assert.True(ProceduralSelector.LooksProcedural("div:has(span:has-text(Ad))"));
        Assert.True(ProceduralSelector.LooksProcedural(".ad:remove()"));
    }

    [Fact]
    public void Sites_get_their_procedural_rules_and_exceptions_take_them_back()
    {
        var set = FilterSet.FromLists(["""
            social.example##div[role="article"]:has-text(Sponsored)
            social.example#?#:xpath(//span[text()="Promoted"]/../..)
            news.example##.story:has-text(Advertisement):upward(2)
            news.example,~live.news.example##.box:remove()
            news.example#@#.story:has-text(Advertisement):upward(2)
            ##div:has-text(generic)
            example.com##div:style(color: red)
            social.example##div:has(> .ad)
            """]);
        Assert.Equal(2, set.Stats.Unsupported); // the generic one, and :style
        var social = set.Cosmetic.PlanFor("www.social.example");
        Assert.Equal(2, social.Procedural!.Count);
        Assert.Contains("div:has(> .ad)", social.SpecificCss); // native :has stays a stylesheet rule
        Assert.DoesNotContain("Sponsored", social.SpecificCss);
        var news = set.Cosmetic.PlanFor("news.example");
        Assert.Equal(["""[{"css":".box"},{"action":"remove"}]"""], news.Procedural!);
        Assert.Null(set.Cosmetic.PlanFor("live.news.example").Procedural);
        Assert.Null(set.Cosmetic.PlanFor("news.example", PageExemption.SpecificHide).Procedural);
        Assert.Null(set.Cosmetic.PlanFor("other.example").Procedural);
    }

    [Fact]
    public void The_engine_is_one_expression() =>
        Assert.StartsWith("(function (rules)", CosmeticFilters.ProceduralScript.TrimStart());
}
