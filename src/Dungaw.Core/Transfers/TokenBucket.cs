namespace Dungaw.Transfers;

/// A speed limit as a bucket of bytes: it fills at the rate, holds a second's
/// worth, and each read takes its bytes out. A read the bucket can't cover puts
/// it in debt, and the reader waits until the debt is paid. Pure: the time is
/// passed in.
public sealed class TokenBucket
{
    double _tokens;
    TimeSpan _last;

    /// Bytes a second.
    public double Rate { get; private set; }
    double Capacity => Rate; // a burst of one second

    public TokenBucket(double bytesPerSecond, TimeSpan now)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bytesPerSecond);
        Rate = bytesPerSecond;
        _tokens = Capacity;
        _last = now;
    }

    /// Takes bytes out; gives back how long to wait before reading more.
    public TimeSpan Take(long bytes, TimeSpan now)
    {
        Refill(now);
        _tokens -= bytes;
        return _tokens >= 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(-_tokens / Rate);
    }

    /// Puts bytes back that were taken but not used; never past one second's worth.
    public void Refund(long bytes, TimeSpan now)
    {
        Refill(now);
        _tokens = Math.Min(Capacity, _tokens + bytes);
    }

    public void SetRate(double bytesPerSecond, TimeSpan now)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bytesPerSecond);
        Refill(now);
        Rate = bytesPerSecond;
        _tokens = Math.Min(_tokens, Capacity);
    }

    void Refill(TimeSpan now)
    {
        double seconds = (now - _last).TotalSeconds;
        if (seconds <= 0) return;
        _tokens = Math.Min(Capacity, _tokens + seconds * Rate);
        _last = now;
    }
}
