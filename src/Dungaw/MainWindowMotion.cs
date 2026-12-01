using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Dungaw.Look;
using Dungaw.Tabs;

namespace Dungaw;

/// How things come and go in the window, all with Motion (the welcome's
/// motion): panels rise over a fading scrim, tabs arrive and leave, the side
/// slides, notes drift up. Only the window's own parts move: a page can't be
/// faded or clipped, so the page itself never does.
public sealed partial class MainWindow
{
    /// The one tab that has just come into the row: its row (or tile) fades in as
    /// it appears. Every other row the lists lay out, or lay out again, stays put.
    Tab? _arriving;

    void SetUpMotion()
    {
        _tabs.Added += tab => _arriving = tab;
        _tabs.Pinned.CollectionChanged += (_, _) => UpdatePinSeparator();
        Selection.BoldSelected(TabsView);
        Selection.BoldSelected(TopTabsView);

        // The page's width is checked after anything that resizes it.
        AppWindow.Changed += (_, e) => { if (e.DidSizeChange) _pages.ResyncSoon(); };
        Root.Loaded += (_, _) =>
        {
            if (Root.XamlRoot is { } root) root.Changed += (_, _) => _pages.ResyncSoon();
        };
        PageHost.SizeChanged += (_, _) => _pages.ResyncSoon();
    }

    // ------------------------------------------------------------ tabs

    void OnTabContainerChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue || args.ItemContainer is not SelectorItem item) return;
        if (sender == PinnedView) item.Margin = _iconsOnly ? new Thickness(0, 0, 0, 4) : new Thickness(0, 0, 4, 4);
        // Rows below one that comes or goes slide to their new places.
        Motion.Glide(item);
        if (item.ContentTemplateRoot is not FrameworkElement row) return;
        bool tile = sender == PinnedView || sender == TopPinnedView;
        if (tile) Lift.SetOn(row, true);
        if (args.Item is Tab tab && tab == _arriving)
        {
            _arriving = null;
            _ = tile ? Motion.Pop(row, 0, 0.7f) : Motion.FadeUp(row, 0, 8, 320);
        }
        else Motion.Rest(row);
    }

    readonly HashSet<Tab> _leaving = [];

    /// A tab (not pinned) leaving: the next one comes to the front at once, the
    /// row slides out, then it closes and the rows below move up.
    async void CloseWithMotion(Tab tab)
    {
        if (!_leaving.Add(tab)) return;
        try
        {
            _tabs.SelectAway(tab);
            if (Motion.On && TabsList.ContainerFromItem(tab) is SelectorItem { ContentTemplateRoot: UIElement row })
                await Motion.SlideOut(row, _state.Settings.TabsOnTop ? 0 : -16, _state.Settings.TabsOnTop ? -8 : 0, 150);
            if (_tabs.All.Contains(tab)) _tabs.Close(tab);
            else
            {
                // Its space went out of sight meanwhile: it closes there.
                foreach (var space in _spaces)
                    if (space.Normal.Remove(tab) | space.Pinned.Remove(tab))
                    {
                        if (space.Selected == tab) space.Selected = space.All.FirstOrDefault();
                        _pages.Remove(tab);
                    }
            }
            if (_tabs.Count == 0) NewTab();
        }
        finally
        {
            _leaving.Remove(tab);
        }
    }

    // ------------------------------------------------------------ panels over the window

    IEnumerable<FrameworkElement> Panels =>
        [SwitcherPanel, HistoryView, SettingsView, HiddenView, BookmarksView, DownloadsView];

    /// The dim behind a panel: fades in, or back in if it was on its way out.
    void ShowScrim()
    {
        if (Motion.IsShown(Scrim)) return;
        bool leaving = Scrim.Visibility == Visibility.Visible;
        _ = Motion.Open(Scrim, e =>
        {
            if (!leaving) return Motion.FadeIn(e, Motion.Fade);
            Motion.FadeTo(e, 1, Motion.Fade);
            return Task.CompletedTask;
        });
    }

    /// A panel that has just been opened rises into place, its first rows coming in after it.
    void EnterPanel(FrameworkElement panel)
    {
        _ = Motion.Open(panel, p => Motion.Rise(p));
        void Laid(object? sender, object e)
        {
            panel.LayoutUpdated -= Laid;
            if (VisualTree.FindChild<ListViewBase>(panel) is not { } list) return;
            var rows = new List<UIElement>();
            for (int i = 0; i < Math.Min(8, list.Items.Count); i++)
                if (list.ContainerFromIndex(i) is SelectorItem { ContentTemplateRoot: UIElement row }) rows.Add(row);
                else if (list.ContainerFromIndex(i) is SelectorItem { Content: UIElement content }) rows.Add(content);
            Motion.Stagger(rows, 70, 22, 8, 320);
        }
        panel.LayoutUpdated += Laid;
    }

    /// Every panel goes (it sinks back as it fades), and the scrim unless another is coming.
    void ClosePanels(bool keepScrim)
    {
        foreach (var panel in Panels)
            if (Motion.IsShown(panel)) _ = Motion.Close(panel, p => Motion.Leave(p, Motion.Exit));
        if (!keepScrim) _ = Motion.Close(Scrim, e => Motion.FadeOut(e, Motion.Fade));
    }

    // ------------------------------------------------------------ the side

    /// Ctrl+S: the side folds away (sliding off first), becomes a strip of icons,
    /// or comes back (sliding in). The column itself snaps: growing it a frame at
    /// a time would make the page lay itself out on every frame.
    async void ToggleFold()
    {
        if (_state.Settings.TabsOnTop) return;
        bool folding = !_state.Settings.SidebarFolded;
        bool away = folding && !LookNow.FoldToIcons;
        KeyboardOutOfSidebar();
        if (away && Motion.On && Sidebar.Visibility == Visibility.Visible && !_sidebarAtEdge)
            await Motion.SlideOut(Sidebar, -20, 0, 150);
        _foldedBeforeAddress = false;
        _state.Settings.SidebarFolded = folding;
        _state.SettingsChanged();
        ApplyLayout();
        if (Sidebar.Visibility != Visibility.Visible || away) { Motion.Rest(Sidebar); return; }
        _ = Motion.SlideIn(Sidebar, folding ? -8 : -16, 280);
    }

    /// The sidebar is about to fold, become a strip or slide away with the keyboard
    /// on something in it (a click there leaves it on a button): the page in front
    /// gets it first. Otherwise WinUI hands it to the next control along, the
    /// address bar, which opens as if clicked.
    void KeyboardOutOfSidebar()
    {
        if (AddressHasKeyboard || FocusedElement() is not DependencyObject focused || !VisualTree.IsInside(focused, Sidebar)) return;
        if (_tabs.Selected is { Url.Length: > 0 } tab) _pages.Focus(tab);
    }
}
