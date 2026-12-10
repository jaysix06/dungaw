using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace Dungaw.Transfers;

/// Opens a download's connections the way browsers do (RFC 8305, "happy
/// eyeballs"). The host's addresses are tried in turn, IPv6 and IPv4
/// alternating, and the next one starts if the last hasn't answered within
/// 250 ms; whichever connects first is used. .NET alone waits for each to fail:
/// an IPv6 address the route doesn't reach would keep each connection waiting
/// out its 15 s timeout, and even a refusal takes Windows 2 s.
/// The address that worked is remembered, so the rest of the download's
/// connections go straight to it.
public sealed class Connector
{
    static readonly TimeSpan NextAfter = TimeSpan.FromMilliseconds(250);

    readonly ConcurrentDictionary<string, IPAddress> _worked = new(StringComparer.OrdinalIgnoreCase);

    /// Where hosts are looked up instead of Windows' resolver: Settings › Connection's
    /// secure DNS, set once as Dungaw starts (null: Windows'). App-wide, as
    /// HttpClient.DefaultProxy is.
    public static Func<string, CancellationToken, Task<IPAddress[]>>? Lookup { get; set; }

    /// For SocketsHttpHandler.ConnectCallback.
    public async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancel)
    {
        var socket = await ConnectAsync(context.DnsEndPoint.Host, context.DnsEndPoint.Port, cancel).ConfigureAwait(false);
        return new NetworkStream(socket, ownsSocket: true);
    }

    public async Task<Socket> ConnectAsync(string host, int port, CancellationToken cancel)
    {
        var addresses = Ordered(await AddressesAsync(host, cancel).ConfigureAwait(false));
        if (_worked.TryGetValue(host, out var known) && addresses.Remove(known)) addresses.Insert(0, known);
        var socket = await RaceAsync(addresses, port, cancel).ConfigureAwait(false);
        if (socket.RemoteEndPoint is IPEndPoint { Address: var address }) _worked[host] = address;
        return socket;
    }

    static async Task<IPAddress[]> AddressesAsync(string host, CancellationToken cancel)
    {
        if (IPAddress.TryParse(host.Trim('[', ']'), out var literal)) return [literal];
        var found = Lookup is { } lookup
            ? await lookup(host, cancel).ConfigureAwait(false)
            : await Dns.GetHostAddressesAsync(host, cancel).ConfigureAwait(false);
        if (found.Length == 0) throw new SocketException((int)SocketError.HostNotFound);
        return found;
    }

    /// The families taking turns, the one the resolver put first leading.
    public static List<IPAddress> Ordered(IReadOnlyList<IPAddress> addresses)
    {
        if (addresses.Count == 0) return [];
        var first = addresses[0].AddressFamily;
        var lead = addresses.Where(a => a.AddressFamily == first).ToList();
        var other = addresses.Where(a => a.AddressFamily != first).ToList();
        var result = new List<IPAddress>(addresses.Count);
        for (int i = 0; i < Math.Max(lead.Count, other.Count); i++)
        {
            if (i < lead.Count) result.Add(lead[i]);
            if (i < other.Count) result.Add(other[i]);
        }
        return result;
    }

    static async Task<Socket> RaceAsync(List<IPAddress> addresses, int port, CancellationToken cancel)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var attempts = new List<Task<Socket>>();
        Exception? last = null;
        int next = 0;
        try
        {
            while (true)
            {
                if (next < addresses.Count) attempts.Add(AttemptAsync(addresses[next++], port, stop.Token));
                if (attempts.Count == 0) throw last ?? new SocketException((int)SocketError.HostUnreachable);
                var waiting = next < addresses.Count ? Task.Delay(NextAfter, stop.Token) : Task.Delay(Timeout.Infinite, stop.Token);
                var done = await Task.WhenAny(attempts.Cast<Task>().Append(waiting)).ConfigureAwait(false);
                if (done == waiting)
                {
                    cancel.ThrowIfCancellationRequested();
                    continue; // no answer yet: the next address starts too
                }
                var attempt = (Task<Socket>)done;
                attempts.Remove(attempt);
                try
                {
                    var socket = await attempt.ConfigureAwait(false);
                    // The others are let go; one that connects anyway is closed.
                    foreach (var loser in attempts)
                        _ = loser.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result.Dispose(); else _ = t.Exception; },
                            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                    return socket;
                }
                catch (Exception e) when (e is SocketException || e is OperationCanceledException && !cancel.IsCancellationRequested)
                {
                    last = e; // a failure starts the next address at once
                }
            }
        }
        finally { stop.Cancel(); }
    }

    static async Task<Socket> AttemptAsync(IPAddress address, int port, CancellationToken cancel)
    {
        var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(new IPEndPoint(address, port), cancel).ConfigureAwait(false);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
