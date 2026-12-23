using System.Diagnostics;
using Microsoft.UI.Dispatching;

namespace Dungaw;

/// For whoever is making Dungaw faster: with DUNGAW_DEBUG and DUNGAW_DEBUG_STALLS set,
/// debug.log says each time the window's thread was busy too long to draw a few frames,
/// for how long, and the last thing Dungaw did before it (CrashWatch.Step).
static class StallWatch
{
    const int LimitMs = 34;

    static readonly bool On = App.DebuggingAlso("STALLS");
    static readonly List<(string What, double At)> Marks = [];

    /// A step of the launch is done: how long after the start goes in the log, all of
    /// them together once the window is quiet, so writing them doesn't slow it.
    public static void Mark(string what)
    {
        if (!On) return;
        lock (Marks) Marks.Add((what, (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds));
    }

    public static void Start(DispatcherQueue queue)
    {
        var up = DateTime.Now - Process.GetCurrentProcess().StartTime;
        App.Debug($"stall: window made {up.TotalMilliseconds:0} ms after the start");
        queue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            Mark("quiet");
            App.Debug($"stall: first quiet moment {Marks[^1].At:0} ms after the start");
            App.Debug("launch: " + string.Join(", ", Marks.Select((m, i) => $"{m.What} +{m.At - (i > 0 ? Marks[i - 1].At : 0):0}")));
        });
        new Thread(() =>
        {
            using var answered = new AutoResetEvent(false);
            while (!App.WindowGone)
            {
                var clock = Stopwatch.StartNew();
                if (!queue.TryEnqueue(DispatcherQueuePriority.High, () => answered.Set())) return;
                string before = CrashWatch.LastStep;
                answered.WaitOne();
                if (clock.ElapsedMilliseconds >= LimitMs)
                    App.Debug($"stall: {clock.ElapsedMilliseconds} ms, after '{before}', then '{CrashWatch.LastStep}'");
                Thread.Sleep(8);
            }
        }) { IsBackground = true, Name = "stalls" }.Start();
    }
}
