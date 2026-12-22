using Dungaw.Shield;

namespace Dungaw.Tests;

public class WorkerRequestTests
{
    const string Chat = "https://chat.example/inbox", News = "https://news.example/story";
    const string Url = "https://cdn.example/x.js";

    static WorkerPage Page(string url, params string[] frames) => new(url, frames);

    static WorkerRequests.Decision Decide(WorkerKind kind, string? origin, string? referer,
        WorkerPage[] pages, string? off = null, string url = Url) =>
        WorkerRequests.Decide(kind, url, origin, referer, pages, page => off is not null && Domains.HostOf(page) == off);

    [Fact]
    public void A_shared_worker_is_judged_by_its_own_site_whichever_tab_hears_of_it()
    {
        // Offered to the unrelated tab first, then to its own: the same answer, counted on its own.
        var decision = Decide(WorkerKind.Shared, "https://chat.example", "https://chat.example/", [Page(News), Page(Chat)]);
        Assert.Equal(("https://chat.example", 1), (decision.JudgeAs, decision.CountFor));
        decision = Decide(WorkerKind.Shared, "https://chat.example", "https://chat.example/", [Page(Chat), Page(News)]);
        Assert.Equal(("https://chat.example", 0), (decision.JudgeAs, decision.CountFor));
    }

    [Fact]
    public void Its_own_requests_are_not_another_tabs_third_party_traffic()
    {
        var set = FilterSet.FromLists(["||chat.example^$third-party\n||tracker.example^$third-party\n||cdn.example^$domain=news.example"]);
        bool Blocked(string url)
        {
            var decision = Decide(WorkerKind.Shared, null, "https://chat.example/worker.js", [Page(News), Page(Chat)], url: url);
            return set.Network.Match(Request.Create(url, decision.JudgeAs, ResourceType.XmlHttpRequest)).Blocked;
        }
        Assert.False(Blocked("https://chat.example/api"));
        Assert.False(Blocked("https://cdn.example/lib.js"));
        // What is third-party to the worker's own site still goes.
        Assert.True(Blocked("https://tracker.example/t"));
    }

    [Fact]
    public void Referer_tells_when_there_is_no_origin()
    {
        Assert.Equal("https://chat.example/worker.js",
            Decide(WorkerKind.Shared, null, "https://chat.example/worker.js", [Page(News)]).JudgeAs);
        Assert.Equal("https://chat.example/",
            Decide(WorkerKind.Shared, "null", "https://chat.example/", [Page(News)]).JudgeAs);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("null", null)]
    [InlineData("chrome-extension://abcdef", null)]
    public void A_shared_worker_that_cant_be_placed_is_let_through(string? origin, string? referer) =>
        Assert.Equal(WorkerRequests.Decision.LetThrough, Decide(WorkerKind.Shared, origin, referer, [Page(News), Page(Chat)]));

    [Fact]
    public void A_service_worker_with_no_headers_goes_by_the_tab_offered_it()
    {
        // All a no-referrer site's page asks for through its service worker looks like this.
        var decision = Decide(WorkerKind.Service, null, null, [Page(Chat), Page(News)]);
        Assert.Equal((Chat, 0), (decision.JudgeAs, decision.CountFor));
        // An extension's worker, or a tab with no web page, is nobody's.
        Assert.Null(Decide(WorkerKind.Service, "chrome-extension://abcdef", null, [Page(Chat)]).JudgeAs);
        Assert.Null(Decide(WorkerKind.Service, null, null, [Page("")]).JudgeAs);
        Assert.Null(Decide(WorkerKind.Service, null, null, []).JudgeAs);
    }

    [Fact]
    public void A_page_opened_through_its_service_worker_is_never_blocked()
    {
        // The Referer is the site the link was on; another tab of the site may be asked first.
        WorkerPage[] pages = [Page(Chat), new(Chat, [], Opening: "https://chat.example/room?1#last")];
        Assert.Null(Decide(WorkerKind.Service, null, "https://news.example/", pages, url: "https://chat.example/room?1").JudgeAs);
        Assert.NotNull(Decide(WorkerKind.Service, null, "https://news.example/", pages, url: "https://chat.example/room?2").JudgeAs);
    }

    [Fact]
    public void Off_for_the_workers_site_lets_it_through_and_off_for_another_does_not()
    {
        WorkerPage[] pages = [Page(News), Page(Chat)];
        Assert.Null(Decide(WorkerKind.Shared, "https://chat.example", null, pages, off: "chat.example").JudgeAs);
        Assert.NotNull(Decide(WorkerKind.Shared, "https://chat.example", null, pages, off: "news.example").JudgeAs);
    }

    [Fact]
    public void A_frames_worker_belongs_to_the_page_the_frame_is_in()
    {
        WorkerPage[] pages = [Page(News), Page("https://blog.example/", "chat.example")];
        var decision = Decide(WorkerKind.Shared, "https://chat.example", null, pages);
        Assert.Equal(("https://chat.example", 1), (decision.JudgeAs, decision.CountFor));
        // Off (or excepted by the lists) for that page: for its frames' workers too.
        Assert.Null(Decide(WorkerKind.Shared, "https://chat.example", null, pages, off: "blog.example").JudgeAs);
        Assert.Null(Decide(WorkerKind.Shared, "https://chat.example", null, [Page(News), pages[1] with { Exempt = true }]).JudgeAs);
    }

    [Fact]
    public void A_worker_with_no_page_open_is_judged_but_counted_nowhere()
    {
        var decision = Decide(WorkerKind.Shared, "https://chat.example", null, [Page(News)]);
        Assert.Equal(("https://chat.example", -1), (decision.JudgeAs, decision.CountFor));
    }
}
