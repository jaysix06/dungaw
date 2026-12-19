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
}
