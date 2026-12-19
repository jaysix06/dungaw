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
        try
        {
            _window = new MainWindow(Program.AddressesIn(_args).ToList());
            _window.Activate();
            if (DebuggingAlso("MEMORY")) _ = LogMemoryAsync();
            if (DebuggingAlso("PANELS")) _window.CheckPanels();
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
        catch (IOException) { }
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

    /// Kept on this computer only, in the data folder, for whoever is fixing it.
    /// crash.log in the data folder (Settings › Advanced › Crash log), for testers to
    /// send: when, which Dungaw on which Windows, and what went wrong.
    internal static string CrashLogPath => AppInfo.PathFor("crash.log");

    internal static void WriteCrash(Exception e, bool closing = false)
    {
        var header = $"{DateTime.Now:u}  Dungaw {AppInfo.Version}  {Environment.OSVersion.VersionString}"
                     + (closing ? "  (Dungaw closed)" : "");
        LogRecorder.NoteCrash(e, closing);
        try { File.AppendAllText(CrashLogPath, $"{header}\n{e}\n\n"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// The window thread's own context, passing everything on as it was, but writing
    /// down whatever escapes before it closes Dungaw.
    sealed class CrashNoting(SynchronizationContext inner) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => inner.Post(Noted(d), state);
        // Send's caller gets what it throws, and may catch it.
        public override void Send(SendOrPostCallback d, object? state) => inner.Send(d, state);
        public override SynchronizationContext CreateCopy() => new CrashNoting(inner.CreateCopy());

        static SendOrPostCallback Noted(SendOrPostCallback d) => s =>
        {
            try { d(s); }
            catch (Exception e)
            {
                WriteCrash(e, closing: true);
                throw;
            }
        };
    }

    /// Another launch of the app passed its addresses here (on a background thread).
    internal void OnRedirected(AppActivationArguments activation)
    {
        var words = activation.Data is ILaunchActivatedEventArgs launch
            ? Program.SplitCommandLine(launch.Arguments)
            : [];
        var urls = Program.AddressesIn(words).ToList();
        _window?.DispatcherQueue.TryEnqueue(() => _window.OpenFromElsewhere(urls));
    }
}
