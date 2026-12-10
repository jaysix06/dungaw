using System.Net;
using Dungaw.Network;
using Dungaw.Store;

namespace Dungaw.Tabs;

/// The connection Dungaw opened with (Settings › Connection), worked out once as
/// it starts. The page engine and Dungaw's own requests (its downloads, filter
/// lists, extensions and updates) all go the same way. The rest of the computer
/// isn't touched.
public sealed class ConnectionNow
{
    /// What Settings › Connection said as Dungaw opened.
    public required ConnectionPrefs Chosen { get; init; }
    public required SecureDns.Choice Dns { get; init; }
    /// The proxy everything goes through, or null for a direct connection.
    public Uri? Proxy { get; init; }
    /// WARP was chosen but wasn't answering in its proxy mode, so Dungaw went direct.
    public bool WarpMissing { get; init; }
    /// The proxy's address in the settings couldn't be read, so Dungaw went direct.
    public bool ProxyUnreadable { get; init; }

    /// Calls and other live connections held to the proxy: on with any route.
    public bool LeakProtection => Proxy is not null;

    /// "direct", "warp" or "proxy": the route in use, not only the one chosen.
    public string Route => Proxy is null ? Routes.Direct : Routes.Of(Chosen.Route);

    static readonly TimeSpan WarpAnswerWithin = TimeSpan.FromMilliseconds(500);

    /// Straight out, no proxy and Windows' lookups: what Dungaw falls back to when
    /// working out the chosen connection fails.
    public static ConnectionNow Direct(ConnectionPrefs prefs) =>
        new() { Chosen = prefs.Copy(), Dns = SecureDns.For("off") };

    /// Never fails: anything going wrong here leaves Dungaw on a direct
    /// connection, since the page engine waits on this before it starts.
    public static async Task<ConnectionNow> StartAsync(ConnectionPrefs prefs)
    {
        try { return await StartChosenAsync(prefs); }
        catch (Exception e)
        {
            App.WriteCrash(e);
            return Direct(prefs);
        }
    }

    static async Task<ConnectionNow> StartChosenAsync(ConnectionPrefs prefs)
    {
        var chosen = prefs.Copy();
        var dns = SecureDns.For(chosen.SecureDns);
        Uri? proxy = null;
        bool warpMissing = false, unreadable = false;
        switch (Routes.Of(chosen.Route))
        {
            case Routes.Proxy:
                proxy = ProxyAddress.Parse(chosen.ProxyAddress).Proxy;
                unreadable = proxy is null;
                break;
            case Routes.Warp:
                if (Warp.Installed && await Warp.AnsweringAsync(chosen.WarpPort, WarpAnswerWithin)) proxy = Warp.ProxyFor(chosen.WarpPort);
                else warpMissing = true;
                break;
        }
        // Through a proxy, it looks the addresses up; direct, Dungaw's own requests
        // ask the secure DNS server the engine asks.
        if (proxy is not null) HttpClient.DefaultProxy = new WebProxy(proxy);
        else if (dns.Server is { } server) Transfers.Connector.Lookup = new DohLookup(server).AddressesAsync;
        App.Debug($"connection: route {Routes.Of(chosen.Route)} -> {(proxy is null ? "direct" : ProxyAddress.ForEngine(proxy))}, dns {dns.Id}");
        return new ConnectionNow { Chosen = chosen, Dns = dns, Proxy = proxy, WarpMissing = warpMissing, ProxyUnreadable = unreadable };
    }

    /// The page engine's switches for this connection.
    public IEnumerable<string> EngineSwitches() =>
        Proxy is null ? [] : Network.EngineSwitches.ForProxy(Proxy);

    /// Set by a restart (Settings › Connection) to the last Dungaw's engine process.
    public const string WaitForEngineVariable = "DUNGAW_WAIT_FOR_ENGINE";

    /// Puts the secure DNS choice where the engine reads it (its Local State), just
    /// before it starts. Only one Dungaw runs, so its engine isn't running yet;
    /// after a restart, the last one's may still be closing (and writing that file),
    /// so it's waited for, a few seconds at most.
    public async Task PrepareEngineAsync(string engineFolder)
    {
        if (Environment.GetEnvironmentVariable(WaitForEngineVariable) is { } waitFor)
        {
            Environment.SetEnvironmentVariable(WaitForEngineVariable, null);
            if (int.TryParse(waitFor, out var pid))
                try
                {
                    using var engine = System.Diagnostics.Process.GetProcessById(pid);
                    using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                    await engine.WaitForExitAsync(stop.Token);
                }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException or OperationCanceledException) { }
        }
        var path = Path.Combine(engineFolder, "EBWebView", "Local State");
        try
        {
            var before = File.Exists(path) ? File.ReadAllText(path) : null;
            // With secure DNS off, the file is left alone unless Dungaw's own
            // choice is in it to take out: the engine owns the rest of it.
            if (Dns.Server is null && !SecureDns.IsIn(before)) return;
            // Null: the file couldn't be read as it should be, so it's not touched.
            if (SecureDns.InLocalState(before, Dns) is not { } after || after == before) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".dungaw";
            File.WriteAllText(temp, after);
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception e)
        {
            App.Debug("secure dns: couldn't write Local State: " + e.Message);
        }
    }
}
