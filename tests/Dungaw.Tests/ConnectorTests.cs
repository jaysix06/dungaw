using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Dungaw.Transfers;

namespace Dungaw.Tests;

public class ConnectorTests
{
    [Fact]
    public void The_families_take_turns_the_first_one_leading()
    {
        IPAddress A(string s) => IPAddress.Parse(s);
        var ordered = Connector.Ordered([A("::1"), A("::2"), A("::3"), A("1.0.0.1"), A("1.0.0.2")]);
        Assert.Equal([A("::1"), A("1.0.0.1"), A("::2"), A("1.0.0.2"), A("::3")], ordered);
        Assert.Equal([A("1.0.0.1"), A("::1")], Connector.Ordered([A("1.0.0.1"), A("::1")]));
        Assert.Empty(Connector.Ordered([]));
    }

    /// localhost is ::1 first; with only IPv4 listening, Windows takes 2 s to say
    /// no on ::1. The IPv4 try starts 250 ms in and wins, and the next
    /// connection goes straight to it.
    [Fact]
    public async Task An_address_that_does_not_answer_is_not_waited_for()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var connector = new Connector();
            var watch = Stopwatch.StartNew();
            using (var socket = await connector.ConnectAsync("localhost", port, default))
                Assert.Equal(IPAddress.Loopback, ((IPEndPoint)socket.RemoteEndPoint!).Address);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1.2), $"took {watch.Elapsed}");

            watch.Restart();
            using (await connector.ConnectAsync("localhost", port, default)) { }
            Assert.True(watch.Elapsed < TimeSpan.FromMilliseconds(200), $"took {watch.Elapsed}");
        }
        finally { listener.Stop(); }
    }

    [Fact]
    public async Task When_no_address_answers_it_fails()
    {
        // A port nobody listens on: both families refuse.
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        await Assert.ThrowsAsync<SocketException>(() => new Connector().ConnectAsync("127.0.0.1", port, default));
    }

    [Fact]
    public async Task Cancelling_stops_it()
    {
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        var watch = Stopwatch.StartNew();
        // A documentation address (TEST-NET-1): nothing answers it. Without a
        // network route it is refused at once instead; either way, no waiting.
        var e = await Assert.ThrowsAnyAsync<Exception>(() => new Connector().ConnectAsync("192.0.2.1", 80, cancel.Token));
        Assert.True(e is OperationCanceledException or SocketException, e.GetType().Name);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"took {watch.Elapsed}");
    }
}
