using System.Net;
using System.Net.Http.Headers;

namespace Dungaw.Transfers;

/// What a download is fetched with: where from, as whom, and how hard.
public sealed class TransferRequest
{
    /// The address the page asked for.
    public required Uri Url { get; init; }
    public string? Referrer { get; init; }
    public string? UserAgent { get; init; }
    /// The page's cookies for an address, as a Cookie header (null for none).
    /// Asked once a host for a few minutes, since it may go through the window's thread.
    public Func<Uri, Task<string?>>? Cookies { get; init; }
    public int Connections { get; init; } = 8;
    public RateLimiter? Limiter { get; init; }
    /// From a private tab: where it came from isn't written on the file.
    public bool IsPrivate { get; init; }

    /// Tests put a fake server here.
    public HttpMessageHandler? Handler { get; init; }
    public TimeSpan ProbeTimeout { get; init; } = TimeSpan.FromSeconds(8);
    /// A read or a reply that takes longer than this counts as a failure.
    public TimeSpan StallTimeout { get; init; } = TimeSpan.FromSeconds(30);
    /// The step of the waits between retries: 1, 2, 4… of these.
    public TimeSpan BackoffUnit { get; init; } = TimeSpan.FromSeconds(1);
    public TimeSpan ProgressEvery { get; init; } = TimeSpan.FromMilliseconds(250);
    /// How often to see whether the file should be flushed and the state saved
    /// (it is when enough was written, or every 30 s).
    public TimeSpan CheckpointEvery { get; init; } = TimeSpan.FromSeconds(2);
    /// Reconnects a connection that went silent (while others received) or keeps a
    /// small part of the speed the others get, and lets a free one take over what
    /// a stalled one hasn't received. Off while a speed limit is set.
    public bool ShedSlow { get; init; } = true;
    /// The shortest silence that counts as stalled.
    public TimeSpan StallAfter { get; init; } = TimeSpan.FromSeconds(2);
    /// How long a connection has to show its speed before it can be found slow.
    public TimeSpan ShedGrace { get; init; } = TimeSpan.FromSeconds(2);
    /// How often a connection looks at how it is doing while it waits for bytes.
    public TimeSpan LookUpEvery { get; init; } = TimeSpan.FromMilliseconds(250);
    /// How often a connection with nothing to do looks for work again.
    public TimeSpan IdleLook { get; init; } = TimeSpan.FromMilliseconds(200);
}

/// A failure worth trying again: a dropped connection, a busy server.
sealed class RetryableException(string reason, int status = 0, TimeSpan? retryAfter = null) : Exception(reason)
{
    public int Status { get; } = status;
    public TimeSpan? RetryAfter { get; } = retryAfter;
    /// The address stopped working (a signed link that ran out, say).
    public bool DeadLink => Status is 401 or 403 or 404 or 410;
}

/// Sends a download's requests: HTTP/1.1 every time (HTTP/2 would put every
/// connection on one), ranges, no decompression, redirects followed by hand
/// with the cookies of each host they lead to.
sealed class Requester : IDisposable
{
    const int MostRedirects = 10;
    static readonly TimeSpan CookiesKeptFor = TimeSpan.FromMinutes(5);

    readonly HttpClient _client;
    readonly TransferRequest _request;
    readonly CookieContainer _set = new(); // what the server set along the way
    readonly Dictionary<string, (string? Value, DateTime At)> _cookies = [];

    public Requester(TransferRequest request)
    {
        _request = request;
        var handler = request.Handler ?? new SocketsHttpHandler
        {
            MaxConnectionsPerServer = Math.Max(1, request.Connections) + 1,
            AutomaticDecompression = DecompressionMethods.None,
            AllowAutoRedirect = false,
            UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(15),
            ConnectCallback = new Connector().ConnectAsync,
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
        };
        _client = new HttpClient(handler, disposeHandler: request.Handler is null) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public void Dispose() => _client.Dispose();

    async Task<string?> CookiesForAsync(Uri url)
    {
        string? fromPage = null;
        if (_request.Cookies is { } ask)
        {
            (string? Value, DateTime At) entry;
            bool cached;
            lock (_cookies) cached = _cookies.TryGetValue(url.Host, out entry) && DateTime.UtcNow - entry.At < CookiesKeptFor;
            if (cached) fromPage = entry.Value;
            else
            {
                try { fromPage = await ask(url).ConfigureAwait(false); }
                catch (Exception) { fromPage = null; }
                lock (_cookies) _cookies[url.Host] = (fromPage, DateTime.UtcNow);
            }
        }
        string fromServer;
        lock (_set) fromServer = _set.GetCookieHeader(url);
        return (fromPage, fromServer) switch
        {
            ({ Length: > 0 } a, { Length: > 0 } b) => a + "; " + b,
            ({ Length: > 0 } a, _) => a,
            (_, { Length: > 0 } b) => b,
            _ => null,
        };
    }

    /// One GET for bytes [from, to] (to null: to the end).
    public async Task<HttpResponseMessage> SendAsync(Uri url, long from, long? to, RangeConditionHeaderValue? ifRange, CancellationToken cancel)
    {
        var message = new HttpRequestMessage(HttpMethod.Get, url)
        {
            Version = HttpVersion.Version11,
            VersionPolicy = HttpVersionPolicy.RequestVersionExact,
        };
        message.Headers.Range = new RangeHeaderValue(from, to);
        if (ifRange is not null) message.Headers.IfRange = ifRange;
        message.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("identity"));
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("*/*"));
        if (_request.UserAgent is { Length: > 0 } agent) message.Headers.TryAddWithoutValidation("User-Agent", agent);
        if (_request.Referrer is { Length: > 0 } referrer && Uri.TryCreate(referrer, UriKind.Absolute, out var page)
            && page.Scheme is "http" or "https")
            message.Headers.Referrer = page;
        if (await CookiesForAsync(url).ConfigureAwait(false) is { } cookie)
            message.Headers.TryAddWithoutValidation("Cookie", cookie);

        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        waiting.CancelAfter(_request.StallTimeout);
        HttpResponseMessage response;
        try { response = await _client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, waiting.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { throw new RetryableException("the server didn't answer"); }
        if (response.Headers.TryGetValues("Set-Cookie", out var setCookies))
            lock (_set)
                foreach (var value in setCookies)
                    try { _set.SetCookies(url, value); } catch (CookieException) { }
        return response;
    }

    /// GETs from an address, following redirects by hand; gives back the reply
    /// and where it came from.
    public async Task<(HttpResponseMessage Response, Uri Url)> FollowAsync(Uri url, long from, long? to, CancellationToken cancel)
    {
        for (int hop = 0; hop <= MostRedirects; hop++)
        {
            var response = await SendAsync(url, from, to, null, cancel).ConfigureAwait(false);
            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308 && response.Headers.Location is { } location)
            {
                response.Dispose();
                var next = location.IsAbsoluteUri ? location : new Uri(url, location);
                if (next.Scheme is not ("http" or "https")) throw new TransferProblem("the link leads somewhere Dungaw can't fetch");
                url = next;
                continue;
            }
            return (response, url);
        }
        throw new TransferProblem("the link redirects too many times");
    }

    /// How long the server asks to wait, if it says.
    public static TimeSpan? RetryAfter(HttpResponseMessage response) => response.Headers.RetryAfter switch
    {
        { Delta: { } delta } => delta,
        { Date: { } date } => date - DateTimeOffset.UtcNow is var wait && wait > TimeSpan.Zero ? wait : TimeSpan.Zero,
        _ => null,
    };
}
