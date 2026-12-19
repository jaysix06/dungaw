namespace Dungaw.Shield;

public enum Party { Any, First, Third }

/// What a page-level exception (@@||site^$document, $generichide, ...) turns off
/// on the pages it matches.
[Flags]
public enum PageExemption
{
    None = 0,
    /// Nothing is blocked on the page.
    Document = 1,
    /// No element is hidden on the page.
    ElemHide = 2,
    /// Only the site's own hiding rules apply; the lists' generic ones don't.
    GenericHide = 4,
    /// Only the generic hiding rules apply.
    SpecificHide = 8,
}

/// One network filter: block (or, with @@, allow) requests whose URL matches
/// its pattern, as limited by its options.
public sealed class NetworkRule
{
    public required string Text { get; init; }
    public required UrlPattern Pattern { get; init; }
    public bool IsException { get; init; }
    public bool Important { get; init; }
    public ResourceType Types { get; init; } = ResourceType.AllSubresources;
    public Party Party { get; init; }
    public string[]? IncludeDomains { get; init; }
    public string[]? ExcludeDomains { get; init; }
    /// For a page-level exception, what it turns off; None for an ordinary rule.
    public PageExemption Exemption { get; init; }

    /// "ads.example.com" for a rule that is only ||ads.example.com^ — filed by host.
    public string? HostKey { get; init; }

    /// The rarer options, kept apart: most rules have none of them, and there are
    /// tens of thousands of rules in memory for as long as Dungaw runs.
    sealed class Rare
    {
        public string? RemoveParam, Redirect, Csp, UrlSkip, UriTransform;
        public string[]? ToInclude, ToExclude, DenyAllow, Methods, NotMethods;
        public Party StrictParty;
        public bool RedirectOnly;
    }

    Rare? _rare;
    Rare More => _rare ??= new Rare();

    /// For a $removeparam rule, what it takes out of a page's address: a name,
    /// a /regex/ for name=value, or "" for every parameter. Null for the rest.
    public string? RemoveParam { get => _rare?.RemoveParam; init { if (value is not null) More.RemoveParam = value; } }

    /// $to=: the hosts the request itself goes to (as $domain= names the page's).
    public string[]? ToInclude { get => _rare?.ToInclude; init { if (value is not null) More.ToInclude = value; } }
    public string[]? ToExclude { get => _rare?.ToExclude; init { if (value is not null) More.ToExclude = value; } }
    /// $denyallow=: hosts the rule never applies to.
    public string[]? DenyAllow { get => _rare?.DenyAllow; init { if (value is not null) More.DenyAllow = value; } }
    /// $method=: the methods it applies to, or never applies to, in capitals.
    public string[]? Methods { get => _rare?.Methods; init { if (value is not null) More.Methods = value; } }
    public string[]? NotMethods { get => _rare?.NotMethods; init { if (value is not null) More.NotMethods = value; } }
    /// $strict1p / $strict3p: the request's host the page's exactly, or not (not only its site).
    public Party StrictParty { get => _rare?.StrictParty ?? Party.Any; init { if (value != Party.Any) More.StrictParty = value; } }
    /// $redirect=name: blocked, and given StandIns' stand-in of that name instead.
    public string? Redirect { get => _rare?.Redirect; init { if (value is not null) More.Redirect = value; } }
    /// $redirect-rule=name: blocks nothing itself; a request another rule blocks
    /// gets the stand-in instead.
    public bool RedirectOnly { get => _rare?.RedirectOnly ?? false; init { if (value) More.RedirectOnly = true; } }
    /// $csp=: a policy for the pages it matches (CspPolicies); blocks nothing.
    public string? Csp { get => _rare?.Csp; init { if (value is not null) More.Csp = value; } }
    /// $urlskip= / $uritransform=: a page's address skipped or rewritten (LinkSkipper); blocks nothing.
    public string? UrlSkip { get => _rare?.UrlSkip; init { if (value is not null) More.UrlSkip = value; } }
    public string? UriTransform { get => _rare?.UriTransform; init { if (value is not null) More.UriTransform = value; } }

    /// Not a block or exception of its own, but something done to a page or request.
    public bool IsAction => _rare is { } r && (r.Csp is not null || r.UrlSkip is not null || r.UriTransform is not null || r.RemoveParam is not null);

    /// ||host^ blocking every kind of request from every page, and nothing else:
    /// all the matcher needs to keep of it is the host.
    public bool IsPlainHostBlock =>
        HostKey is not null && !IsException && !Important && Types == ResourceType.AllSubresources
        && Party == Party.Any && IncludeDomains is null && ExcludeDomains is null
        && Exemption == PageExemption.None && _rare is null;

    public bool AppliesTo(Request request)
    {
        if ((Types & request.Type) == 0) return false;
        if (Party == Party.Third && !request.ThirdParty) return false;
        if (Party == Party.First && request.ThirdParty) return false;
        if (_rare is { } rare && !RareAllow(rare, request)) return false;
        if (!DomainsAllow(request.PageHost)) return false;
        if (HostKey is not null) return Domains.Matches(request.Host, HostKey);
        return Pattern.Matches(request);
    }

    /// $strict1p/3p, $method=, $denyallow= and $to=.
    static bool RareAllow(Rare rare, Request request)
    {
        if (rare.StrictParty != Party.Any)
        {
            bool sameHost = request.Host == request.PageHost;
            if (rare.StrictParty == Party.First ? !sameHost : sameHost) return false;
        }
        if (rare.Methods is not null && Array.IndexOf(rare.Methods, request.Method) < 0) return false;
        if (rare.NotMethods is not null && Array.IndexOf(rare.NotMethods, request.Method) >= 0) return false;
        var host = request.Host;
        if (rare.DenyAllow is not null)
            foreach (var d in rare.DenyAllow)
                if (Domains.Matches(host, d)) return false;
        if (rare.ToExclude is not null)
            foreach (var d in rare.ToExclude)
                if (Domains.Matches(host, d)) return false;
        if (rare.ToInclude is null) return true;
        foreach (var d in rare.ToInclude)
            if (Domains.Matches(host, d)) return true;
        return false;
    }

    /// Whether the page's host passes this rule's domain= option.
    public bool DomainsAllow(string pageHost)
    {
        if (IncludeDomains is null && ExcludeDomains is null) return true;
        if (ExcludeDomains is not null)
            foreach (var d in ExcludeDomains)
                if (Domains.Matches(pageHost, d)) return false;
        if (IncludeDomains is null) return true;
        foreach (var d in IncludeDomains)
            if (Domains.Matches(pageHost, d)) return true;
        return false;
    }

    /// The same rule for other kinds of request.
    public NetworkRule WithTypes(ResourceType types) => new()
    {
        Text = Text, Pattern = Pattern, IsException = IsException, Important = Important, Types = types,
        Party = Party, IncludeDomains = IncludeDomains, ExcludeDomains = ExcludeDomains, Exemption = Exemption,
        HostKey = HostKey, RemoveParam = RemoveParam, ToInclude = ToInclude, ToExclude = ToExclude,
        DenyAllow = DenyAllow, Methods = Methods, NotMethods = NotMethods, StrictParty = StrictParty,
        Redirect = Redirect, RedirectOnly = RedirectOnly, Csp = Csp, UrlSkip = UrlSkip, UriTransform = UriTransform,
    };

    public override string ToString() => Text;
}
