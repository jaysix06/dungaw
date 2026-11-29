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
        }
        catch (Exception e)
        {
            WriteCrash(e);
            throw;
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
