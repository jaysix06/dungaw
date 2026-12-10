using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Dungaw.Network;

/// Settings › Connection › Secure DNS: who answers Dungaw's address lookups.
public static class SecureDns
{
    /// Server: the DNS-over-HTTPS address, or null for Windows' own lookups.
    public sealed record Choice(string Id, string Name, string About, string? Server);

    public static readonly IReadOnlyList<Choice> All =
    [
        new("off", "Off", "Addresses are looked up the way Windows does it, usually by your internet provider.", null),
        new("cloudflare", "Cloudflare 1.1.1.1",
            "Addresses are looked up by Cloudflare over an encrypted connection, so your internet provider can't see or change them. Nothing is blocked.",
            "https://cloudflare-dns.com/dns-query"),
        new("malware", "Cloudflare, blocking malware",
            "Cloudflare's 1.1.1.2: encrypted lookups, and sites known for malware or phishing don't load.",
            "https://security.cloudflare-dns.com/dns-query"),
        new("family", "Cloudflare, blocking malware and adult sites",
            "Cloudflare's 1.1.1.3: encrypted lookups, and sites with malware, phishing or adult content don't load.",
            "https://family.cloudflare-dns.com/dns-query"),
    ];

    public static Choice For(string? id) => All.FirstOrDefault(c => c.Id == id) ?? All[0];

    /// The page engine's Local State with a choice in it. The engine has no switch
    /// for secure DNS; it reads it from there as it starts, where Edge keeps its own
    /// "Use secure DNS". "secure" has no fallback: a lookup the server can't answer
    /// fails rather than quietly going back to the internet provider. Off takes
    /// Dungaw's choice back out, and the engine does as it would by default.
    /// Everything else in the file is kept as it was. Null when the file is there
    /// but can't be read as the engine's settings: it's the engine's, and writing
    /// it afresh would lose everything in it (the key its saved sign-ins need).
    public static string? InLocalState(string? localState, Choice choice)
    {
        JsonObject root;
        if (string.IsNullOrWhiteSpace(localState)) root = [];
        else if (Parse(localState) is { } parsed) root = parsed;
        else return null;
        var dns = root["dns_over_https"] as JsonObject;
        if (choice.Server is { } server)
        {
            if (dns is null) root["dns_over_https"] = dns = [];
            dns["mode"] = "secure";
            dns["templates"] = server;
        }
        else if (dns is not null)
        {
            dns.Remove("mode");
            dns.Remove("templates");
            if (dns.Count == 0) root.Remove("dns_over_https");
        }
        return root.ToJsonString();
    }

    /// Whether a Local State carries a secure DNS server (Dungaw's choice, or
    /// Edge's own "secure" mode): only then does turning it off change the file.
    public static bool IsIn(string? localState) =>
        !string.IsNullOrWhiteSpace(localState)
        && Parse(localState)?["dns_over_https"] is JsonObject dns
        && (dns.ContainsKey("mode") || dns.ContainsKey("templates"));

    /// The file as an object, or null if it isn't one (or isn't JSON at all, or
    /// repeats a name, which JsonObject refuses).
    static JsonObject? Parse(string text)
    {
        try
        {
            if (JsonNode.Parse(text) is not JsonObject root) return null;
            _ = root.Count; // reads every name now, so a repeated one fails here
            return root;
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException) { return null; }
    }
}

/// Settings › Connection › Route Dungaw through.
public static class Routes
{
    public const string Direct = "direct", Warp = "warp", Proxy = "proxy";

    /// A stored route, anything unknown read as direct.
    public static string Of(string? id) => id is Warp or Proxy ? id : Direct;
}

/// A proxy's address as typed, made into one the page engine and .NET both take.
public static class ProxyAddress
{
    static readonly string[] Schemes = ["http", "https", "socks4", "socks5"];

    /// The proxy ("socks5://host:1080"), or what's wrong with the text, in a few words.
    public static (Uri? Proxy, string? Problem) Parse(string? text)
    {
        var rest = (text ?? "").Trim();
        if (rest.Length == 0) return (null, "Type the proxy's address");
        var scheme = "http";
        int sep = rest.IndexOf("://", StringComparison.Ordinal);
        if (sep >= 0)
        {
            scheme = rest[..sep].ToLowerInvariant() switch { "socks" or "socks5h" => "socks5", var s => s };
            rest = rest[(sep + 3)..];
        }
        if (!Schemes.Contains(scheme)) return (null, "Start it with http://, https://, socks4:// or socks5://");
        rest = rest.TrimEnd('/');
        if (rest.Contains('@')) return (null, "Leave the name and password out of the address");
        if (rest.IndexOfAny(['/', '?', '#', ' ']) >= 0) return (null, "Only the host and port, like proxy.example.com:1080");
        if (!Uri.TryCreate($"{scheme}://{rest}", UriKind.Absolute, out var uri) || uri.Host.Length == 0)
            return (null, "That isn't an address");
        int port = uri.Port > 0 ? uri.Port : DefaultPort(scheme);
        if (port is < 1 or > 65535) return (null, "The port should be from 1 to 65535");
        return (new Uri($"{scheme}://{uri.Host}:{port}"), null);
    }

    static int DefaultPort(string scheme) => scheme switch { "https" => 443, "http" => 80, _ => 1080 };

    /// As the page engine's --proxy-server wants it: "socks5://host:1080".
    public static string ForEngine(Uri proxy) => $"{proxy.Scheme}://{proxy.Host}:{proxy.Port}";
}

/// Cloudflare WARP (the Cloudflare One client), when it's installed and in its
/// proxy mode: a SOCKS5 proxy on 127.0.0.1 that tunnels only what's sent to it.
public static class Warp
{
    public const int DefaultPort = 40000;

    public static string CliPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Cloudflare", "Cloudflare WARP", "warp-cli.exe");

    public static bool Installed => File.Exists(CliPath);

    public static int PortOf(int port) => port is >= 1 and <= 65535 ? port : DefaultPort;

    public static Uri ProxyFor(int port) => new($"socks5://127.0.0.1:{PortOf(port)}");

    /// Whether a SOCKS5 proxy answers on 127.0.0.1:port: it takes a greeting that
    /// offers no sign-in and agrees to it. Nothing is sent anywhere else.
    public static async Task<bool> AnsweringAsync(int port, TimeSpan within)
    {
        using var stop = new CancellationTokenSource(within);
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, PortOf(port)), stop.Token).ConfigureAwait(false);
            await socket.SendAsync(new byte[] { 5, 1, 0 }, SocketFlags.None, stop.Token).ConfigureAwait(false);
            var reply = new byte[2];
            for (int got = 0; got < reply.Length;)
            {
                int n = await socket.ReceiveAsync(reply.AsMemory(got), SocketFlags.None, stop.Token).ConfigureAwait(false);
                if (n == 0) return false;
                got += n;
            }
            return reply[0] == 5 && reply[1] == 0;
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException or IOException) { return false; }
    }
}

/// The page engine's switches for a connection.
public static class EngineSwitches
{
    /// Everything through the proxy, and the leak protection that comes with it:
    /// calls and other live connections (WebRTC) may only use the proxy, so they
    /// can't show a site the computer's own address. Edge's engine takes the
    /// policy as --webrtc-ip-handling-policy and ignores Chromium's own
    /// --force-webrtc-ip-handling-policy; both are given, for either.
    public static IReadOnlyList<string> ForProxy(Uri proxy) =>
    [
        "--proxy-server=" + ProxyAddress.ForEngine(proxy),
        "--webrtc-ip-handling-policy=" + LeakPolicy,
        "--force-webrtc-ip-handling-policy=" + LeakPolicy,
    ];

    const string LeakPolicy = "disable_non_proxied_udp";
}

/// Looks up addresses over DNS-over-HTTPS, for the downloads Dungaw fetches
/// itself, so they ask the same server the page engine does.
public sealed class DohLookup(string server)
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

    public async Task<IPAddress[]> AddressesAsync(string host, CancellationToken cancel)
    {
        var v4 = QueryAsync(host, "A", cancel);
        var v6 = QueryAsync(host, "AAAA", cancel);
        var (four, six) = (await v4.ConfigureAwait(false), await v6.ConfigureAwait(false));
        // IPv4 first; Connector takes the two families in turn.
        var found = four.Concat(six).ToArray();
        if (found.Length == 0) throw new SocketException((int)SocketError.HostNotFound);
        return found;
    }

    async Task<IPAddress[]> QueryAsync(string host, string type, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{server}?name={Uri.EscapeDataString(host)}&type={type}");
        request.Headers.Accept.ParseAdd("application/dns-json");
        using var response = await Http.SendAsync(request, cancel).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return AddressesIn(await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false));
    }

    /// The addresses in a DNS JSON answer (A and AAAA records; names it leads
    /// through, CNAMEs, are skipped). None for a name that doesn't exist.
    public static IPAddress[] AddressesIn(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("Status", out var status) && status.GetInt32() != 0) return [];
        if (!root.TryGetProperty("Answer", out var answers) || answers.ValueKind != JsonValueKind.Array) return [];
        var found = new List<IPAddress>();
        foreach (var answer in answers.EnumerateArray())
        {
            if (!answer.TryGetProperty("type", out var type) || type.GetInt32() is not (1 or 28)) continue;
            if (answer.TryGetProperty("data", out var data) && IPAddress.TryParse(data.GetString(), out var address))
                found.Add(address);
        }
        return [.. found];
    }
}
