package app.dungaw.browser.shield

enum class Party { Any, First, Third }

/**
 * What a page-level exception (@@||site^$document, $generichide, ...) turns off
 * on the pages it matches. Flags, joined with [or].
 */
@JvmInline
value class PageExemption(val bits: Int) {
    infix fun or(other: PageExemption) = PageExemption(bits or other.bits)
    infix fun and(other: PageExemption) = PageExemption(bits and other.bits)
    /** Whether any of other's exemptions are among these. */
    fun has(other: PageExemption) = (bits and other.bits) != 0

    companion object {
        val None = PageExemption(0)
        /** Nothing is blocked on the page. */
        val Document = PageExemption(1)
        /** No element is hidden on the page. */
        val ElemHide = PageExemption(2)
        /** Only the site's own hiding rules apply; the lists' generic ones don't. */
        val GenericHide = PageExemption(4)
        /** Only the generic hiding rules apply. */
        val SpecificHide = PageExemption(8)
    }
}

/**
 * One network filter: block (or, with @@, allow) requests whose URL matches
 * its pattern, as limited by its options.
 */
class NetworkRule(
    val text: String,
    val pattern: UrlPattern,
    val isException: Boolean = false,
    val important: Boolean = false,
    val types: ResourceType = ResourceType.AllSubresources,
    val party: Party = Party.Any,
    val includeDomains: List<String>? = null,
    val excludeDomains: List<String>? = null,
    /** For a page-level exception, what it turns off; None for an ordinary rule. */
    val exemption: PageExemption = PageExemption.None,
    /** "ads.example.com" for a rule that is only ||ads.example.com^ — filed by host. */
    val hostKey: String? = null,
    /**
     * For a $removeparam rule, what it takes out of a page's address: a name,
     * a /regex/ for name=value, or "" for every parameter. Null for the rest.
     */
    val removeParam: String? = null,
) {
    /**
     * ||host^ blocking every kind of request from every page, and nothing else:
     * all the matcher needs to keep of it is the host.
     */
    val isPlainHostBlock: Boolean
        get() = hostKey != null && !isException && !important && types == ResourceType.AllSubresources &&
            party == Party.Any && includeDomains == null && excludeDomains == null &&
            exemption == PageExemption.None && removeParam == null

    fun appliesTo(request: Request): Boolean {
        if (!types.overlaps(request.type)) return false
        if (party == Party.Third && !request.thirdParty) return false
        if (party == Party.First && request.thirdParty) return false
        if (!domainsAllow(request.pageHost)) return false
        if (hostKey != null) return Domains.matches(request.host, hostKey)
        return pattern.matches(request)
    }

    /** Whether the page's host passes this rule's domain= option. */
    fun domainsAllow(pageHost: String): Boolean {
        if (includeDomains == null && excludeDomains == null) return true
        if (excludeDomains != null) for (d in excludeDomains) if (Domains.matches(pageHost, d)) return false
        if (includeDomains == null) return true
        for (d in includeDomains) if (Domains.matches(pageHost, d)) return true
        return false
    }

    override fun toString() = text
}
