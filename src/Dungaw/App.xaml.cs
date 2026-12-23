using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Windows.ApplicationModel.Activation;

namespace Dungaw;

public partial class App : Application
{
    readonly string[] _args;
    MainWindow? _window;

    public static new App? Current { get; private set; }

    public App(string[] args)
    {
        _args = args;
        Current = this;
        InitializeComponent();
        UnhandledException += (_, e) => WriteCrash(e.Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => WriteCrash(e.Exception);
        // One on a thread of its own closes Dungaw without the window's handler
        // seeing it: written down first, so a sudden close leaves a trace.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) WriteCrash(ex, closing: e.IsTerminating);
        };
    }

    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        // What an async void handler throws goes back to the window's dispatcher
        // queue, which closes Dungaw at once, without UnhandledException above: it's
        // written down on its way there (opening Extensions did that, leaving no trace).
        if (SynchronizationContext.Current is { } ui and not CrashNoting)
            SynchronizationContext.SetSynchronizationContext(new CrashNoting(ui));
        CrashWatch.Start();
        try
        {
            StallWatch.Mark("launched");
            _window = new MainWindow(LaunchArgs.Parse(_args));
            _window.Activate();
            if (_window.Content is FrameworkElement content) content.Loaded += (_, _) => OpenAsked();
            StallWatch.Mark("shown");
            JumpList.Update();
            StallWatch.Mark("jump list");
            if (DebuggingAlso("MEMORY")) _ = LogMemoryAsync();
            if (DebuggingAlso("STALLS")) StallWatch.Start(_window.DispatcherQueue);
            if (DebuggingAlso("PANELS")) _window.CheckPanels();
            if (DebuggingAlso("ADDRESS")) _window.CheckAddress(Environment.GetEnvironmentVariable("DUNGAW_DEBUG_ADDRESS")!);
            if (DebuggingAlso("LIFE")) _window.CheckPageLife();
            if (DebuggingAlso("SWITCH")) _window.CheckSwitching();
            if (DebuggingAlso("BOOKMARKS")) _window.CheckBookmarks();
            if (DebuggingAlso("CLOSE")) _window.CheckClosing(Environment.GetEnvironmentVariable("DUNGAW_DEBUG_CLOSE")!);
            if (DebuggingAlso("CRASH")) CrashWatch.CrashForCheck();
        }
        catch (Exception e)
        {
            WriteCrash(e);
            throw;
        }
    }

    /// For whoever is fixing something: with DUNGAW_DEBUG set, Debug writes a line
    /// to debug.log in the data folder, on this computer only.
    internal static bool Debugging => Environment.GetEnvironmentVariable("DUNGAW_DEBUG") is { Length: > 0 };

    /// Debugging, and also DUNGAW_DEBUG_{what} set: the noisier logs (PAGES, SW, CONSOLE).
    internal static bool DebuggingAlso(string what) =>
        Debugging && Environment.GetEnvironmentVariable("DUNGAW_DEBUG_" + what) is { Length: > 0 };

    internal static void Debug(string message)
    {
        // Settings › Advanced › Record a log: in its file, with or without DUNGAW_DEBUG.
        LogRecorder.Note(message);
        if (!Debugging) return;
        try { File.AppendAllText(AppInfo.PathFor("debug.log"), $"{DateTime.Now:T} {message}\n"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// With DUNGAW_DEBUG_MEMORY too: every 5 seconds, how much memory the app holds,
    /// and how much of it is .NET's own.
    static async Task LogMemoryAsync()
    {
        while (true)
        {
            await Task.Delay(TimeSpan.FromSeconds(5));
            using var self = System.Diagnostics.Process.GetCurrentProcess();
            var gc = GC.GetGCMemoryInfo();
            Debug($"memory: private {self.PrivateMemorySize64 / 1048576} MB, working set {self.WorkingSet64 / 1048576} MB, " +
                  $".NET heap {GC.GetTotalMemory(false) / 1048576} MB (committed {gc.TotalCommittedBytes / 1048576} MB)");
        }
    }

    /// crash.log in the data folder (Settings › Advanced › Crash log), for testers to
    /// send: when, which Dungaw on which Windows, and what went wrong. Kept on this
    /// computer only. What ends Dungaw before it can write here is added on the next
    /// launch (CrashWatch).
    internal static string CrashLogPath => AppInfo.PathFor("crash.log");

    internal static void WriteCrash(Exception e, bool closing = false)
    {
        var header = $"{Words.Stamp(DateTime.Now)}  Dungaw {AppInfo.Version}  {Environment.OSVersion.VersionString}"
                     + (closing ? "  (Dungaw closed)" : "");
        LogRecorder.NoteCrash(e, closing);
        AppendCrashLog($"{header}\n{e}\n\n");
    }

    static readonly Lock CrashLogGate = new();

    internal static void AppendCrashLog(string entry)
    {
        lock (CrashLogGate)
        {
            try { File.AppendAllText(CrashLogPath, entry); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// The window has closed. Its thread still runs what was already waiting (a timer,
    /// the rest of an async method) for a moment, with nothing left to draw on.
    internal static bool WindowGone { get; set; }

    /// The window thread's own context, passing everything on as it was, but writing
    /// down whatever escapes before it closes Dungaw. Once the window is gone nothing
    /// is lost by it, and it goes no further.
    sealed class CrashNoting(SynchronizationContext inner) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => inner.Post(Noted(d), state);
        // Send's caller gets what it throws, and may catch it.
        public override void Send(SendOrPostCallback d, object? state) => inner.Send(d, state);
        public override SynchronizationContext CreateCopy() => new CrashNoting(inner.CreateCopy());

        static SendOrPostCallback Noted(SendOrPostCallback d) => s =>
        {
            try { d(s); }
            catch (Exception e) when (WindowGone) { Debug("after the window closed: " + e.Message); }
            catch (Exception e)
            {
                WriteCrash(e, closing: true);
                throw;
            }
        };
    }

    /// Another launch of the app passed its addresses, or the jump list's New tab
    /// or New private tab, here (on a background thread).
    internal static void OnRedirected(AppActivationArguments activation)
    {
        Asked.Enqueue(activation.Data is ILaunchActivatedEventArgs l ? l.Arguments : "");
        if (Current is { _window: { } window } app) window.DispatcherQueue.TryEnqueue(app.OpenAsked);
    }

    /// The command lines of launches handed to this copy, not opened yet.
    static readonly System.Collections.Concurrent.ConcurrentQueue<string> Asked = new();

    void OpenAsked()
    {
        // Not before the window has its tabs back, nor once it has closed (that ended in a crash).
        if (WindowGone || _window?.Content is not FrameworkElement { IsLoaded: true }) return;
        while (Asked.TryDequeue(out var line)) _window.OpenFromElsewhere(LaunchArgs.Parse(line));
    }

    /// The window has closed: what was handed to it too late to open goes to a new Dungaw.
    internal static void PassOnMissed()
    {
        while (Asked.TryDequeue(out var line))
        {
            if (Environment.ProcessPath is not { } exe) return;
            var words = LaunchArgs.SplitCommandLine(line).Where(w => !w.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, words) { UseShellExecute = false })?.Dispose(); }
            catch (System.ComponentModel.Win32Exception e) { WriteCrash(e); }
        }
    }
}
