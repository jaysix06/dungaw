using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Dungaw.Look;
using Dungaw.Network;
using Dungaw.Tabs;

namespace Dungaw;

// Settings › Connection: secure DNS, the route Dungaw goes through, and the leak
// protection that comes with a route. The engine reads them as it starts, so the
// card at the top says what Dungaw opened with, and offers a restart when what's
// chosen differs.
public sealed partial class SettingsPanel
{
    /// Settings › Connection › Restart Dungaw.
    public event Action? RestartRequested;

    /// What Dungaw opened with; null while it's still being worked out.
    ConnectionNow? Running => _pages.Connection.IsCompletedSuccessfully ? _pages.Connection.Result : null;

    /// WARP answering in proxy mode, as last seen.
    bool? _warpAnswering;

    void OpenConnection()
    {
        var c = _state.Settings.Connection;
        if (SecureDnsBox.Items.Count == 0)
            foreach (var choice in SecureDns.All) SecureDnsBox.Items.Add(choice.Name);
        SecureDnsBox.SelectedIndex = SecureDns.All.ToList().IndexOf(SecureDns.For(c.SecureDns));
        bool installed = Warp.Installed;
        WarpItem.IsEnabled = installed;
        WarpItem.Content = installed ? "Cloudflare WARP" : "Cloudflare WARP (not installed)";
        var route = Routes.Of(c.Route);
        if (route == Routes.Warp && !installed) route = Routes.Direct;
        RouteBox.SelectedItem = RouteBox.Items.OfType<ComboBoxItem>().First(i => (string)i.Tag == route);
        WarpPortBox.Value = Warp.PortOf(c.WarpPort);
        ProxyAddressBox.Text = c.ProxyAddress;
        ShowConnection(animate: false);
        _ = CheckWarpAsync();
    }

    void OnConnectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        var c = _state.Settings.Connection;
        if (SecureDnsBox.SelectedIndex >= 0) c.SecureDns = SecureDns.All[SecureDnsBox.SelectedIndex].Id;
        if (RouteBox.SelectedItem is ComboBoxItem { Tag: string route }) c.Route = route;
        Changed();
        ShowConnection(animate: true);
        if (ReferenceEquals(sender, RouteBox) && Routes.Of(c.Route) == Routes.Warp) _ = CheckWarpAsync();
    }

    void OnWarpPortChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_loading) return;
        var c = _state.Settings.Connection;
        if (double.IsNaN(sender.Value)) { sender.Value = Warp.PortOf(c.WarpPort); return; }
        c.WarpPort = Warp.PortOf((int)Math.Round(sender.Value));
        Changed();
        ShowConnection(animate: false);
        _ = CheckWarpAsync();
    }

    void OnProxyAddressChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        _state.Settings.Connection.ProxyAddress = ProxyAddressBox.Text.Trim();
        Changed();
        ShowConnection(animate: false);
    }

    void ShowConnection(bool animate)
    {
        var c = _state.Settings.Connection;
        var route = Routes.Of(c.Route);
        var dns = SecureDns.For(c.SecureDns);
        Reveal(WarpOptions, route == Routes.Warp, animate);
        Reveal(ProxyOptions, route == Routes.Proxy, animate);

        SecureDnsCard.Description = route == Routes.Direct
            ? dns.About
            : dns.About + " While Dungaw goes through WARP or a proxy, the route looks addresses up instead.";
        RouteCard.Description = route switch
        {
            Routes.Warp => "Everything Dungaw loads goes through Cloudflare's network, encrypted, by way of the WARP app in its proxy mode. Sites see a Cloudflare address instead of yours.",
            Routes.Proxy => "Everything Dungaw loads goes through a proxy, such as one from a VPN service. Sites see the proxy's address instead of yours.",
            _ => "Dungaw connects to each site itself. Sites see your computer's address.",
        };

        var (_, problem) = ProxyAddress.Parse(c.ProxyAddress);
        bool showProblem = route == Routes.Proxy && problem is not null && c.ProxyAddress.Length > 0;
        ProxyAddressCard.Description = showProblem
            ? problem + "."
            : "From your VPN or proxy service: socks5://host:port for a SOCKS proxy, or http:// or https:// and the host and port. Proxies that ask for a name and password may not work.";
        ProxyAddressCard.SetWarning(showProblem);

        LeakState.Text = route == Routes.Direct ? "Off" : "On";
        ShowWarp();
        ShowRunning();
    }

    /// The card at the top: what Dungaw opened with, and a restart when that's
    /// no longer what's chosen.
    void ShowRunning()
    {
        if (Running is not { } now)
        {
            RouteTitle.Text = "Starting…";
            RouteText.Text = "";
            ConnectionRestartButton.Visibility = Visibility.Collapsed;
            return;
        }
        RouteIcon.Glyph = now.Proxy is null ? "" : "";
        RouteTitle.Text = now.Route switch
        {
            Routes.Warp => "Going through Cloudflare WARP",
            Routes.Proxy => "Going through a proxy",
            _ => "Connecting directly",
        };
        var lines = new List<string>();
        if (now.WarpMissing) lines.Add("WARP wasn't answering in proxy mode when Dungaw opened, so it connected directly.");
        if (now.ProxyUnreadable) lines.Add("The proxy address couldn't be read when Dungaw opened, so it connected directly.");
        lines.Add(now.Proxy is not null
            ? "Addresses are looked up by the route. Leak protection is on."
            : now.Dns.Server is null ? "Secure DNS is off." : $"Secure DNS: {now.Dns.Name}.");

        var chosen = _state.Settings.Connection;
        bool differs = !chosen.SameAs(now.Chosen);
        bool warpBack = now.WarpMissing && _warpAnswering == true && Routes.Of(chosen.Route) == Routes.Warp;
        bool restart = differs || warpBack;
        if (differs) lines.Add("Restart Dungaw to use what you've chosen.");
        else if (warpBack) lines.Add("WARP is answering now: restart Dungaw to go through it.");
        RouteText.Text = string.Join(" ", lines);
        if (restart != (ConnectionRestartButton.Visibility == Visibility.Visible))
            Motion.Toggle(ConnectionRestartButton, restart, b => Motion.Pop(b, 0, 0.85f), b => Motion.FadeOut(b, 150));
    }

    void ShowWarp()
    {
        int port = Warp.PortOf(_state.Settings.Connection.WarpPort);
        (WarpStatusCard.Description, bool warn, bool offer) = _warpAnswering switch
        {
            true => ($"WARP is in proxy mode and answering on port {port}.", false, false),
            false => ($"WARP isn't answering on port {port}. It has to be connected and in proxy mode, which tunnels only the apps that use it, like Dungaw. Use proxy mode switches the WARP app to it; the rest of the computer then stops going through WARP.", true, true),
            null => ("Looking for WARP…", false, false),
        };
        WarpStatusCard.SetWarning(warn);
        WarpProxyModeButton.Visibility = offer ? Visibility.Visible : Visibility.Collapsed;
    }

    async Task CheckWarpAsync()
    {
        if (!Warp.Installed) { _warpAnswering = false; return; }
        _warpAnswering = await Warp.AnsweringAsync(_state.Settings.Connection.WarpPort, TimeSpan.FromMilliseconds(600));
        ShowWarp();
        ShowRunning();
    }

    /// Switches the WARP app to proxy mode (on the port chosen here) and connects it.
    async void OnWarpProxyModeClick(object sender, RoutedEventArgs e)
    {
        WarpProxyModeButton.IsEnabled = false;
        WarpStatusCard.Description = "Switching WARP to proxy mode…";
        WarpStatusCard.SetWarning(false);
        int port = Warp.PortOf(_state.Settings.Connection.WarpPort);
        string? failed = null;
        if (port != Warp.DefaultPort) failed = await WarpCliAsync("proxy", "port", port.ToString());
        failed ??= await WarpCliAsync("mode", "proxy");
        failed ??= await WarpCliAsync("connect");
        // Connecting takes WARP a moment.
        for (int i = 0; i < 10 && failed is null; i++)
        {
            if (await Warp.AnsweringAsync(port, TimeSpan.FromMilliseconds(500))) break;
            await Task.Delay(500);
        }
        WarpProxyModeButton.IsEnabled = true;
        await CheckWarpAsync();
        if (failed is not null && _warpAnswering != true)
        {
            WarpStatusCard.Description = $"WARP didn't switch: {failed} Open the Cloudflare One app to check it's set up and signed in.";
            WarpStatusCard.SetWarning(true);
        }
    }

    /// Runs warp-cli; null when it worked, else what it said.
    static async Task<string?> WarpCliAsync(params string[] args)
    {
        var start = new ProcessStartInfo(Warp.CliPath)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var a in args) start.ArgumentList.Add(a);
        try
        {
            using var process = Process.Start(start)!;
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var output = process.StandardOutput.ReadToEndAsync(stop.Token);
            var error = process.StandardError.ReadToEndAsync(stop.Token);
            await process.WaitForExitAsync(stop.Token);
            if (process.ExitCode == 0) return null;
            var said = ((await error).Trim() is { Length: > 0 } e ? e : (await output).Trim()).Split('\n')[0].Trim();
            return said.Length > 0 ? said.TrimEnd('.') + "." : $"warp-cli stopped with code {process.ExitCode}.";
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or OperationCanceledException or InvalidOperationException)
        {
            return ex is OperationCanceledException ? "warp-cli didn't answer." : ex.Message;
        }
    }

    void OnConnectionRestartClick(object sender, RoutedEventArgs e)
    {
        ConnectionRestartButton.IsEnabled = false;
        RestartRequested?.Invoke();
    }
}
