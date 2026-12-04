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
    }

    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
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
    internal static void WriteCrash(Exception e)
    {
        try { File.AppendAllText(AppInfo.PathFor("crash.log"), $"{DateTime.Now:u}\n{e}\n\n"); }
        catch (IOException) { }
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
