using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dungaw.Network;
using Dungaw.Store;

namespace Dungaw.Tests;

public class ConnectionTests
{
    [Theory]
    [InlineData("socks5://127.0.0.1:40000", "socks5://127.0.0.1:40000")]
    [InlineData("SOCKS://proxy.example.com:1080", "socks5://proxy.example.com:1080")]
    [InlineData("socks5h://proxy.example.com", "socks5://proxy.example.com:1080")]
    [InlineData("socks4://10.0.0.2:9050", "socks4://10.0.0.2:9050")]
    [InlineData("proxy.example.com:8080", "http://proxy.example.com:8080")]
    [InlineData("http://proxy.example.com", "http://proxy.example.com:80")]
    [InlineData("https://proxy.example.com/", "https://proxy.example.com:443")]
    [InlineData("  https://proxy.example.com:8443  ", "https://proxy.example.com:8443")]
    [InlineData("socks5://[::1]:1080", "socks5://[::1]:1080")]
    public void A_proxy_address_is_read_into_one_the_engine_takes(string typed, string engine)
    {
        var (proxy, problem) = ProxyAddress.Parse(typed);
        Assert.Null(problem);
        Assert.Equal(engine, ProxyAddress.ForEngine(proxy!));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ftp://proxy.example.com:21")]
    [InlineData("socks5://user:secret@proxy.example.com:1080")]
    [InlineData("http://proxy.example.com:8080/path")]
    [InlineData("http://proxy.example.com:99999")]
    [InlineData("socks5://:1080")]
    public void An_address_that_will_not_do_says_why(string typed)
    {
        var (proxy, problem) = ProxyAddress.Parse(typed);
        Assert.Null(proxy);
        Assert.False(string.IsNullOrWhiteSpace(problem));
    }

    [Fact]
    public void A_route_brings_leak_protection_with_its_proxy()
    {
        var switches = EngineSwitches.ForProxy(new Uri("socks5://127.0.0.1:40000"));
        Assert.Contains("--proxy-server=socks5://127.0.0.1:40000", switches);
        // The name Edge's engine reads (Chromium's own, with "force-", it ignores).
        Assert.Contains("--webrtc-ip-handling-policy=disable_non_proxied_udp", switches);
    }

    [Fact]
    public void Secure_dns_goes_into_the_engines_local_state_and_keeps_the_rest()
    {
        const string before = """{"browser":{"enabled_labs_experiments":["a"]},"dns_over_https":{"automatic_mode_fallback_to_doh":true},"profile":{"info_cache":{}}}""";
        var after = JsonNode.Parse(SecureDns.InLocalState(before, SecureDns.For("malware"))!)!;
        Assert.Equal("secure", (string?)after["dns_over_https"]!["mode"]);
        Assert.Equal("https://security.cloudflare-dns.com/dns-query", (string?)after["dns_over_https"]!["templates"]);
        Assert.True((bool)after["dns_over_https"]!["automatic_mode_fallback_to_doh"]!);
        Assert.Equal("a", (string?)after["browser"]!["enabled_labs_experiments"]![0]);
        Assert.NotNull(after["profile"]!["info_cache"]);
    }

    [Fact]
    public void Turning_secure_dns_off_takes_only_dungaws_choice_back_out()
    {
        var on = SecureDns.InLocalState("""{"x":1,"dns_over_https":{"automatic_mode_fallback_to_doh":true}}""", SecureDns.For("family"))!;
        var off = JsonNode.Parse(SecureDns.InLocalState(on, SecureDns.For("off"))!)!;
        Assert.Null(off["dns_over_https"]!["mode"]);
        Assert.Null(off["dns_over_https"]!["templates"]);
        Assert.True((bool)off["dns_over_https"]!["automatic_mode_fallback_to_doh"]!);
        Assert.Equal(1, (int)off["x"]!);

        var bare = JsonNode.Parse(SecureDns.InLocalState(SecureDns.InLocalState("{}", SecureDns.For("cloudflare")), SecureDns.For("off"))!)!;
        Assert.Null(bare["dns_over_https"]);
    }

    [Fact]
    public void A_missing_local_state_is_started_afresh()
    {
        foreach (var start in new string?[] { null, "" })
        {
            var after = JsonNode.Parse(SecureDns.InLocalState(start, SecureDns.For("cloudflare"))!)!;
            Assert.Equal("https://cloudflare-dns.com/dns-query", (string?)after["dns_over_https"]!["templates"]);
        }
    }

    [Fact]
    public void A_local_state_that_cant_be_read_is_never_written_over()
    {
        foreach (var start in new[] { "not json", "[1,2]", """{"a":1,"a":2}""" })
        {
            Assert.Null(SecureDns.InLocalState(start, SecureDns.For("cloudflare")));
            Assert.Null(SecureDns.InLocalState(start, SecureDns.For("off")));
        }
    }

    [Fact]
    public void Only_a_local_state_with_a_secure_server_needs_changing_when_off()
    {
        Assert.False(SecureDns.IsIn(null));
        Assert.False(SecureDns.IsIn("""{"browser":{"x":1}}"""));
        Assert.False(SecureDns.IsIn("""{"dns_over_https":{"automatic_mode_fallback_to_doh":true}}"""));
        Assert.False(SecureDns.IsIn("not json"));
        Assert.True(SecureDns.IsIn(SecureDns.InLocalState("{}", SecureDns.For("family"))));
    }

    [Fact]
    public void Unknown_choices_read_as_off_and_direct()
    {
        Assert.Equal("off", SecureDns.For("nonsense").Id);
        Assert.Equal("off", SecureDns.For(null).Id);
        Assert.Equal(Routes.Direct, Routes.Of("nonsense"));
        Assert.Equal(Routes.Warp, Routes.Of("warp"));
    }

    [Fact]
    public void Only_what_the_engine_would_start_with_counts_as_a_change()
    {
        var running = new ConnectionPrefs { Route = "direct", ProxyAddress = "socks5://a:1", WarpPort = 40001 };
        // The proxy address and WARP port only matter on their own routes.
        Assert.True(running.SameAs(new ConnectionPrefs { Route = "direct", ProxyAddress = "", WarpPort = 40000 }));
        Assert.False(running.SameAs(new ConnectionPrefs { Route = "warp" }));
        Assert.False(running.SameAs(new ConnectionPrefs { SecureDns = "cloudflare" }));
        var proxied = new ConnectionPrefs { Route = "proxy", ProxyAddress = "socks5://a:1" };
        Assert.False(proxied.SameAs(new ConnectionPrefs { Route = "proxy", ProxyAddress = "socks5://b:1" }));
        Assert.True(proxied.SameAs(new ConnectionPrefs { Route = "proxy", ProxyAddress = " socks5://a:1 " }));
    }

    [Fact]
    public void Connection_settings_are_kept_with_the_rest()
    {
        var settings = new Settings { Connection = { SecureDns = "family", Route = "proxy", ProxyAddress = "socks5://h:1080", WarpPort = 41000 } };
        var json = JsonSerializer.Serialize(settings, StoreJson.Default.Settings);
        Assert.Contains("\"connection\"", json);
        var back = JsonSerializer.Deserialize(json, StoreJson.Default.Settings)!.Connection;
        Assert.Equal(("family", "proxy", "socks5://h:1080", 41000), (back.SecureDns, back.Route, back.ProxyAddress, back.WarpPort));
        // A settings file from before has none: direct, secure DNS off.
        var old = JsonSerializer.Deserialize("{}", StoreJson.Default.Settings)!.Connection;
        Assert.Equal(("off", "direct", Warp.DefaultPort), (old.SecureDns, old.Route, old.WarpPort));
    }

    [Fact]
    public void Sound_from_the_engine_starts_off_even_where_1_1_9_turned_it_on()
    {
        Assert.False(new Settings().Look.ShareSoundInEngine);
        // 1.1.9 wrote its own name, on by default: read as off.
        var upgraded = JsonSerializer.Deserialize("""{"look":{"shareSound":true}}""", StoreJson.Default.Settings)!;
        Assert.False(upgraded.Look.ShareSoundInEngine);
        var chosen = new Settings { Look = { ShareSoundInEngine = true } };
        var back = JsonSerializer.Deserialize(JsonSerializer.Serialize(chosen, StoreJson.Default.Settings), StoreJson.Default.Settings)!;
        Assert.True(back.Look.ShareSoundInEngine);
    }

    [Fact]
    public void A_dns_answer_gives_its_addresses_and_skips_the_names_it_leads_through()
    {
        const string answer = """
            {"Status":0,"Answer":[
              {"name":"www.example.com","type":5,"TTL":60,"data":"example.com."},
              {"name":"example.com","type":1,"TTL":60,"data":"93.184.215.14"},
              {"name":"example.com","type":28,"TTL":60,"data":"2606:2800:21f:cb07:6820:80da:af6b:8b2c"}]}
            """;
        Assert.Equal([IPAddress.Parse("93.184.215.14"), IPAddress.Parse("2606:2800:21f:cb07:6820:80da:af6b:8b2c")],
            DohLookup.AddressesIn(answer));
        Assert.Empty(DohLookup.AddressesIn("""{"Status":3}"""));
        Assert.Empty(DohLookup.AddressesIn("""{"Status":0}"""));
    }

    [Fact]
    public async Task Warp_counts_as_answering_only_when_a_socks5_proxy_agrees()
    {
        // A SOCKS5 proxy: takes the greeting, agrees to no sign-in.
        using (var socks = new FakeServer(new byte[] { 5, 0 }))
            Assert.True(await Warp.AnsweringAsync(socks.Port, TimeSpan.FromSeconds(2)));
        // Something else on the port: it answers, but not as SOCKS5 would.
        using (var other = new FakeServer("HTTP"u8.ToArray()))
            Assert.False(await Warp.AnsweringAsync(other.Port, TimeSpan.FromSeconds(2)));
        // Nothing there: no, without waiting out Windows' retries.
        int free = FreePort();
        var started = DateTime.UtcNow;
        Assert.False(await Warp.AnsweringAsync(free, TimeSpan.FromMilliseconds(300)));
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(1.5));
    }

    static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    /// Accepts connections on a loopback port and answers each with the same bytes.
    sealed class FakeServer : IDisposable
    {
        readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        public int Port { get; }

        public FakeServer(byte[] reply)
        {
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _ = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        using var client = await _listener.AcceptTcpClientAsync();
                        var stream = client.GetStream();
                        await stream.ReadExactlyAsync(new byte[3]);
                        await stream.WriteAsync(reply);
                        await Task.Delay(200);
                    }
                }
                catch (Exception e) when (e is SocketException or ObjectDisposedException or IOException or InvalidOperationException) { }
            });
        }

        public void Dispose() => _listener.Stop();
    }
}
