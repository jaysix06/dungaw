using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace Dungaw;

/// One window, always: a second launch hands its addresses (and the jump list's
/// --new-tab or --new-private-tab, LaunchArgs) to the first and quits.
public static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        StallWatch.Mark("main");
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
        StallWatch.Mark("velopack");

        WinRT.ComWrappersSupport.InitializeComWrappers();

        // Before the key is taken, so nothing handed to this copy goes unheard.
        AppInstance.GetCurrent().Activated += (_, e) => App.OnRedirected(e);
        var key = AppInfo.DevProfile is null ? "main" : "main-" + AppInfo.DevProfile;
        for (var trying = Stopwatch.StartNew(); AppInstance.FindOrRegisterForKey(key) is { IsCurrent: false } main;)
        {
            if (HandOver(main)) return 0;
            // It closed instead, and its place is free in a moment.
            if (trying.Elapsed > TimeSpan.FromSeconds(5)) break;
            Thread.Sleep(50);
        }
        // Copies installed before Dungaw registered itself, or whose entries went missing.
        StallWatch.Mark("one instance");
        Updates.BrowserRegistration.Refresh();
        StallWatch.Mark("registration");

        Application.Start(p =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            StallWatch.Mark("winui");
            _ = new App(args);
            StallWatch.Mark("app");
        });
        App.PassOnMissed();
        return 0;
    }

    /// Hands this launch to the copy that's open. False when that one has closed: it may
    /// have been closing already, and one that's gone never answers, so waiting on it
    /// alone left a Dungaw that nobody saw and that never opened.
    static bool HandOver(AppInstance main)
    {
        Process other;
        try { other = Process.GetProcessById((int)main.ProcessId); }
        catch (ArgumentException) { return false; }
        using (other)
        {
            var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
            // Redirecting waits on the other process; not on this STA thread.
            var handed = Task.Run(() => main.RedirectActivationToAsync(activation).AsTask());
            var gone = Task.Run(() => other.WaitForExitAsync());
            // Still there but not answering after this long: it's stuck, and a second window
            // would work on the same files.
            int first = Task.WaitAny([handed, gone], TimeSpan.FromSeconds(30));
            return first < 0 || handed.IsCompletedSuccessfully;
        }
    }
}
