using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Dungaw;

/// Hands memory back to Windows once something big has been read and let go (the filter
/// lists, the wall's picture): a window sitting idle would hold on to it for good.
///
/// It stops the window for about a tenth of a second (pages run on: they're in processes
/// of their own), so it waits for a moment when nobody is typing or moving the mouse.
/// Done in the background it doesn't stop anything, but gives back next to nothing.
static partial class Tidy
{
    /// Long enough for the rest of a launch to be over, and for one tidying to do for all of it.
    static readonly TimeSpan After = TimeSpan.FromSeconds(3);
    const int StillForMs = 1500;
    static readonly TimeSpan WaitAtMost = TimeSpan.FromMinutes(5);
    static int _asked;

    public static void Soon()
    {
        int mine = Interlocked.Increment(ref _asked);
        _ = Task.Run(async () =>
        {
            await Task.Delay(After);
            for (var waited = Stopwatch.StartNew(); !Still() && waited.Elapsed < WaitAtMost;) await Task.Delay(500);
            // Asked again meanwhile: that one does for this too.
            if (mine != Volatile.Read(ref _asked) || App.WindowGone) return;
            var took = Stopwatch.StartNew();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            App.Debug($"memory tidied in {took.ElapsedMilliseconds} ms");
        });
    }

    /// No key, click or mouse movement for a moment, in any window.
    static bool Still()
    {
        var last = new LastInput { Size = 8 };
        return !GetLastInputInfo(ref last) || unchecked((uint)Environment.TickCount - last.Tick) >= StillForMs;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct LastInput { public int Size; public uint Tick; }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLastInputInfo(ref LastInput last);
}
