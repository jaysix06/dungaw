using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Dungaw.Store;
using Dungaw.Tabs;
using Windows.Graphics;

namespace Dungaw;

/// Windows pages ask for with a size or place of their own (Messenger's calls,
/// sign-in windows) open as windows of their own (PopupWindow), not as tabs.
public sealed partial class MainWindow
{
    /// The pop-up windows open now, by the tab their page belongs to.
    readonly Dictionary<Tab, PopupWindow> _popupWindows = [];

    void SetUpPopupWindows()
    {
        _pages.PopupWindowRequested += OnPopupWindowRequested;
        // An ad a page's new tab or window was sent on to ($popup): it goes.
        _pages.PopupBlocked += tab =>
        {
            if (_popupWindows.TryGetValue(tab, out var window)) window.Close();
            else if (_tabs.All.Contains(tab)) CloseTab(tab);
        };
        // They go with the main window.
        Closed += (_, _) =>
        {
            foreach (var popup in _popupWindows.Values.ToList()) popup.Close();
        };
    }

    async void OnPopupWindowRequested(Tab opener, CoreWebView2NewWindowRequestedEventArgs e, Windows.Foundation.Deferral deferral)
    {
        var tab = new Tab(e.Uri, "", false, opener.IsPrivate, opener.ProfileName)
        {
            PopupFrom = opener.PageUrl,
            PopupOpened = DateTime.UtcNow,
        };
        var window = new PopupWindow(opener, tab, Root.ActualTheme);
        window.Place(e.WindowFeatures,
            new RectInt32(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height), DpiScale());
        _popupWindows[tab] = window;
        window.Closed += (_, _) => _popupWindows.Remove(tab);
        window.Activate();
        App.Debug($"pop-up window for {e.Uri}");

        WebView2? view = null;
        bool closedEarly = false;
        // The page closed itself (window.close(), the call ended).
        void Closed() => DispatcherQueue.TryEnqueue(() =>
        {
            if (view is null) closedEarly = true;
            else window.Close();
        });
        view = await _pages.HostWindowAsync(opener, tab, window.Host, e, deferral, Closed);
        if (view is null || closedEarly)
        {
            window.Close();
            return;
        }
        window.Show(view);
    }

    /// A pop-up window's page asks for something not decided yet: asked in that
    /// window, remembered as anywhere else. False when tab isn't one of theirs.
    bool AskInPopupWindow(Tab tab, CoreWebView2PermissionRequestedEventArgs e, Windows.Foundation.Deferral deferral)
    {
        if (!_popupWindows.TryGetValue(tab, out var popup)) return false;
        var site = Domains.Site(Domains.HostOf(e.Uri)) is { Length: > 0 } s ? s : "This page";
        var kind = e.PermissionKind.ToString();
        popup.Ask(e, deferral, $"{site} wants to {PermissionVerb(kind)}." + (tab.IsPrivate ? " (Remembered only while this is open.)" : ""),
            (args, allow) =>
            {
                var decision = allow ? SiteDecision.Allow : SiteDecision.Block;
                if (tab.IsPrivate) tab.PrivatePermissions[kind] = decision;
                else _state.Sites.SetDecision(Domains.HostOf(args.Uri), kind, decision);
                args.State = StateOf(decision);
            });
        return true;
    }

    /// Whether a tab has a pop-up window open (a call): it stays awake for it.
    bool HasPopupWindow(Tab tab) => _popupWindows.Values.Any(p => p.Opener == tab);
}
