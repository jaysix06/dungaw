namespace Dungaw.Store;

public enum SiteDecision { Ask, Allow, Block }

/// What a site's tabs do once you leave them (the site card's "In the background").
/// Automatic: they freeze after a minute and sleep after the set time, except
/// chat and mail (Domains.IsLiveSite), which only sleep, since freezing drops
/// their live connection. Always awake: never frozen, never asleep. Let it sleep:
/// frozen and asleep like any other site, chat and mail included.
public enum SiteBackground { Automatic, AlwaysAwake, LetSleep }

public static class SiteBackgrounds
{
    /// The choices as the site card names them, in SiteBackground's order.
    public static readonly IReadOnlyList<string> Names = ["Automatic", "Always awake", "Let it sleep"];

    /// Whether a tab of host may be frozen when out of sight.
    public static bool MayFreeze(SiteBackground choice, string host) => choice switch
    {
        SiteBackground.AlwaysAwake => false,
        SiteBackground.LetSleep => true,
        _ => !Domains.IsLiveSite(host),
    };

    /// Whether a tab may sleep (let go of its page) after the set time or when memory runs short.
    public static bool MaySleep(SiteBackground choice) => choice != SiteBackground.AlwaysAwake;
}

/// What you've decided for one site.
public sealed class SitePrefs
{
    /// Permission kind ("Camera", "Microphone", "Geolocation", "Notifications"...) to Allow or Block.
    public Dictionary<string, SiteDecision> Permissions { get; set; } = [];
    /// What its tabs do in the background.
    public SiteBackground Background { get; set; }
    /// Before Background: true kept the site awake. Read from older files, never written.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool KeepAwake
    {
        get => false;
        set { if (value && Background == SiteBackground.Automatic) Background = SiteBackground.AlwaysAwake; }
    }
    /// Pop-ups it opens without a click are let through.
    public bool AllowPopups { get; set; }
    /// Its tabs make no sound.
    public bool Muted { get; set; }

    public bool IsEmpty => Permissions.Count == 0 && Background == SiteBackground.Automatic && !AllowPopups && !Muted;
}

/// Per-site choices (permissions, in the background, pop-ups, sound), keyed by site so
/// www.example.com and news.example.com share them. In sites.json.
public sealed class Sites
{
    readonly Dictionary<string, SitePrefs> _bySite;

    public event Action? Changed;

    public Sites() : this([]) { }

    public Sites(Dictionary<string, SitePrefs> bySite) =>
        _bySite = new Dictionary<string, SitePrefs>(bySite.Where(kv => kv.Value is not null), StringComparer.Ordinal);

    public Dictionary<string, SitePrefs> Snapshot() =>
        _bySite.Where(kv => !kv.Value.IsEmpty).ToDictionary(kv => kv.Key, kv => kv.Value);

    public IEnumerable<string> Known => _bySite.Where(kv => !kv.Value.IsEmpty).Select(kv => kv.Key).Order();

    /// The key for a host: its site ("bbc.co.uk" for "news.bbc.co.uk").
    public static string Key(string host) => Domains.Site(host.Trim().ToLowerInvariant());

    public SitePrefs? Get(string host) => host.Length == 0 ? null : _bySite.GetValueOrDefault(Key(host));

    SitePrefs GetOrAdd(string host)
    {
        var key = Key(host);
        if (!_bySite.TryGetValue(key, out var prefs)) _bySite[key] = prefs = new SitePrefs();
        return prefs;
    }

    public SiteDecision Decision(string host, string kind) =>
        Get(host)?.Permissions.GetValueOrDefault(kind, SiteDecision.Ask) ?? SiteDecision.Ask;

    public void SetDecision(string host, string kind, SiteDecision decision)
    {
        if (host.Length == 0) return;
        var prefs = GetOrAdd(host);
        if (decision == SiteDecision.Ask) prefs.Permissions.Remove(kind);
        else prefs.Permissions[kind] = decision;
        Changed?.Invoke();
    }

    public SiteBackground Background(string host) => Get(host)?.Background ?? SiteBackground.Automatic;

    public void SetBackground(string host, SiteBackground choice)
    {
        if (host.Length == 0) return;
        GetOrAdd(host).Background = choice;
        Changed?.Invoke();
    }

    public bool AllowPopups(string host) => Get(host)?.AllowPopups == true;

    public void SetAllowPopups(string host, bool on)
    {
        if (host.Length == 0) return;
        GetOrAdd(host).AllowPopups = on;
        Changed?.Invoke();
    }

    public bool Muted(string host) => Get(host)?.Muted == true;

    public void SetMuted(string host, bool on)
    {
        if (host.Length == 0) return;
        GetOrAdd(host).Muted = on;
        Changed?.Invoke();
    }

    /// Forgets every choice for the site.
    public void Forget(string host)
    {
        if (_bySite.Remove(Key(host))) Changed?.Invoke();
    }
}
