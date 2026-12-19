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

    /// For a $removeparam rule, what it takes out of a page's address: a name,
    /// a /regex/ for name=value, or "" for every parameter. Null for the rest.
    public string? RemoveParam { get; init; }

    /// ||host^ blocking every kind of request from every page, and nothing else:
    /// all the matcher needs to keep of it is the host.
    public bool IsPlainHostBlock =>
        HostKey is not null && !IsException && !Important && Types == ResourceType.AllSubresources
        && Party == Party.Any && IncludeDomains is null && ExcludeDomains is null
        && Exemption == PageExemption.None && RemoveParam is null;

    public bool AppliesTo(Request request)
    {
        if ((Types & request.Type) == 0) return false;
        if (Party == Party.Third && !request.ThirdParty) return false;
        if (Party == Party.First && request.ThirdParty) return false;
        if (!DomainsAllow(request.PageHost)) return false;
        if (HostKey is not null) return Domains.Matches(request.Host, HostKey);
        return Pattern.Matches(request);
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
        HostKey = HostKey, RemoveParam = RemoveParam,
    };

    public override string ToString() => Text;
}
