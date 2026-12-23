using Microsoft.UI.Dispatching;

namespace Dungaw.Look;

/// Does something once things have been quiet for a while, on the UI thread:
/// each Poke starts the wait again, so a burst of changes (a resize, typing,
/// settings saved) is one call. Not once the window has closed.
public sealed class Debounce
{
    readonly DispatcherQueueTimer _timer;

    public Debounce(DispatcherQueue queue, TimeSpan quiet, Action act)
    {
        _timer = queue.CreateTimer();
        _timer.Interval = quiet;
        _timer.IsRepeating = false;
        _timer.Tick += (_, _) => { if (!App.WindowGone) act(); };
    }

    public Debounce(DispatcherQueue queue, int quietMs, Action act) : this(queue, TimeSpan.FromMilliseconds(quietMs), act) { }

    public void Poke()
    {
        _timer.Stop();
        _timer.Start();
    }

    public void Cancel() => _timer.Stop();
}
