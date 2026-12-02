using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Dungaw.Look;
using Dungaw.Tabs;

namespace Dungaw;

/// A link opened in a new tab stays behind the page you're reading; a small button
/// at the page's corner takes you to it, for a few seconds (longer under the pointer).
public sealed partial class MainWindow
{
    Tab? _goToTab;
    int _goToCount;
    Debounce? _goToAway;

    /// Opens tab in the background and offers the button to go to it.
    Tab AddInBackground(Tab tab, Tab? after)
    {
        _tabs.Add(tab, after: after, select: false);
        ShowGoToTab(tab);
        return tab;
    }

    void ShowGoToTab(Tab tab)
    {
        bool shown = Motion.IsShown(GoToTab) && _goToTab is not null;
        if (_goToTab is not null) _goToTab.PropertyChanged -= OnGoToTabChanged;
        _goToTab = tab;
        _goToCount = shown ? _goToCount + 1 : 1;
        tab.PropertyChanged += OnGoToTabChanged;
        FillGoToTab();
        if (!shown) _ = Motion.Open(GoToTab, e => Motion.Pop(e, 0, 0.85f));
        else _ = Motion.Pop(GoToTabMain, 0, 0.94f);
        _goToAway ??= new Debounce(DispatcherQueue, 8000, HideGoToTab);
        _goToAway.Poke();
    }

    void FillGoToTab()
    {
        if (_goToTab is not { } tab) return;
        GoToTabTitle.Text = _goToCount > 1 ? $"{_goToCount} tabs opened behind this one" : tab.DisplayTitle;
        GoToTabLabel.Text = _goToCount > 1 ? "Go to the newest" : "Go to tab";
        GoToTabIcon.Source = tab.Icon;
        GoToTabIcon.Visibility = tab.Icon is null ? Visibility.Collapsed : Visibility.Visible;
        GoToTabGlyph.Visibility = tab.Icon is null ? Visibility.Visible : Visibility.Collapsed;
    }

    // Its title and icon arrive as the page loads.
    void OnGoToTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Tab.Title) or nameof(Tab.Icon) or nameof(Tab.Url)) FillGoToTab();
    }

    void HideGoToTab()
    {
        _goToAway?.Cancel();
        if (_goToTab is not null) _goToTab.PropertyChanged -= OnGoToTabChanged;
        _goToTab = null;
        _goToCount = 0;
        if (Motion.IsShown(GoToTab)) _ = Motion.Close(GoToTab, e => Motion.FadeOut(e, 160));
    }

    void OnGoToTabClick(object sender, RoutedEventArgs e)
    {
        var tab = _goToTab;
        HideGoToTab();
        if (tab is not null && _tabs.All.Contains(tab)) _tabs.Select(tab);
    }

    void OnGoToTabDismissClick(object sender, RoutedEventArgs e) => HideGoToTab();

    // It waits while the pointer is on it.
    void OnGoToTabPointerEntered(object sender, PointerRoutedEventArgs e) => _goToAway?.Cancel();
    void OnGoToTabPointerExited(object sender, PointerRoutedEventArgs e) { if (_goToTab is not null) _goToAway?.Poke(); }
}
