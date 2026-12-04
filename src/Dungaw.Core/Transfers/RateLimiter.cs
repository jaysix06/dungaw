using System.Diagnostics;

namespace Dungaw.Transfers;

/// One speed limit shared by every download Dungaw handles itself. Its rate can
/// change while they run; any change, or turning it off, lets whoever is waiting
/// go at once.
public sealed class RateLimiter
{
    readonly object _lock = new();
    readonly Stopwatch _clock = Stopwatch.StartNew();
    TokenBucket? _bucket;
    CancellationTokenSource _changed = new();

    /// Bytes a second, or null for no limit.
    public double? Limit
    {
        get { lock (_lock) return _bucket?.Rate; }
    }

    public void SetLimit(double? bytesPerSecond)
    {
        CancellationTokenSource old;
        lock (_lock)
        {
            if (bytesPerSecond is not > 0) _bucket = null;
            else if (_bucket is null) _bucket = new TokenBucket(bytesPerSecond.Value, _clock.Elapsed);
            else if (_bucket.Rate == bytesPerSecond.Value) return;
            else _bucket.SetRate(bytesPerSecond.Value, _clock.Elapsed);
            old = _changed;
            _changed = new CancellationTokenSource();
        }
        old.Cancel();
        old.Dispose();
    }

    /// Gives back bytes paid for but not kept (another connection had them).
    public void Refund(int bytes)
    {
        if (bytes <= 0) return;
        lock (_lock) _bucket?.Refund(bytes, _clock.Elapsed);
    }

    /// Pays for bytes just read; returns once reading more is allowed.
    public async ValueTask WaitAsync(int bytes, CancellationToken cancel)
    {
        TimeSpan wait;
        CancellationToken changed;
        lock (_lock)
        {
            if (_bucket is null) return;
            wait = _bucket.Take(bytes, _clock.Elapsed);
            changed = _changed.Token;
        }
        if (wait <= TimeSpan.Zero) return;
        using var either = CancellationTokenSource.CreateLinkedTokenSource(cancel, changed);
        try { await Task.Delay(wait, either.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { /* the limit changed */ }
    }
}
