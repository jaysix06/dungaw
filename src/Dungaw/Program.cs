using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace Dungaw;

/// One window, always: a second launch hands its addresses to the first and quits.
public static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        // First of all: the installer and updater call the app with their own
        // arguments (install, update, uninstall) and expect it to answer and quit.
        // A downloaded update is also swapped in here, before anything opens.
        // Installing, updating and uninstalling also put Dungaw on Windows' list of
        // browsers, or take it off.
        Velopack.VelopackApp.Build()
            .SetAutoApplyOnStartup(true)
            .OnAfterInstallFastCallback(_ => Updates.BrowserRegistration.Register())
            .OnAfterUpdateFastCallback(_ => Updates.BrowserRegistration.Register())
            .OnBeforeUninstallFastCallback(_ => Updates.BrowserRegistration.Unregister())
            .Run();

        WinRT.ComWrappersSupport.InitializeComWrappers();

        var main = AppInstance.FindOrRegisterForKey(AppInfo.DevProfile is null ? "main" : "main-" + AppInfo.DevProfile);
        if (!main.IsCurrent)
        {
            var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
            // Redirecting waits on the other process; not on this STA thread.
            Task.Run(() => main.RedirectActivationToAsync(activation).AsTask()).Wait();
            return 0;
        }
        main.Activated += (_, e) => App.Current?.OnRedirected(e);
        // Copies installed before Dungaw registered itself, or whose entries went missing.
        Updates.BrowserRegistration.Refresh();

        Application.Start(p =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App(args);
        });
        return 0;
    }

    /// The addresses among command-line words: "https://..." or things like
    /// "example.com", skipping the program's own path.
    public static IEnumerable<string> AddressesIn(IEnumerable<string> words)
    {
        foreach (var raw in words)
        {
            var word = raw.Trim().Trim('"');
            if (word.Length == 0 || word.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
            if (word.StartsWith('-')) continue;
            if (File.Exists(word)) { yield return new Uri(Path.GetFullPath(word)).AbsoluteUri; continue; }
            if (Address.Omnibox.AsAddress(word) is { } url) yield return url;
        }
    }

    /// Splits a command line as Windows does, quotes included.
    public static List<string> SplitCommandLine(string commandLine)
    {
        var words = new List<string>();
        var current = new System.Text.StringBuilder();
        bool quoted = false;
        foreach (var c in commandLine)
        {
            if (c == '"') { quoted = !quoted; continue; }
            if (char.IsWhiteSpace(c) && !quoted)
            {
                if (current.Length > 0) { words.Add(current.ToString()); current.Clear(); }
                continue;
            }
            current.Append(c);
        }
        if (current.Length > 0) words.Add(current.ToString());
        return words;
    }
}
