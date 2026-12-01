using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Dungaw.Tabs;
using Windows.System;

namespace Dungaw;

public sealed partial class Switcher : UserControl
{
    List<Tab> _tabs = [];

    public event Action<Tab>? Chosen;
    public event Action? Dismissed;

    public Switcher()
    {
        InitializeComponent();
        Look.Selection.BoldSelected(Results);
    }

    public void Open(List<Tab> tabs, Tab? current)
    {
        _tabs = tabs;
        Query.Text = "";
        Filter();
        Visibility = Visibility.Visible;
        // Start one below the current tab, so Ctrl+K, Enter flips back and forth.
        int at = current is null ? -1 : tabs.IndexOf(current);
        Results.SelectedIndex = tabs.Count == 0 ? -1 : (at + 1) % tabs.Count;
        DispatcherQueue.TryEnqueue(() => Query.Focus(FocusState.Programmatic));
    }

    void OnQueryChanged(object sender, TextChangedEventArgs e) => Filter();

    void Filter()
    {
        var q = Query.Text.Trim();
        var matches = q.Length == 0
            ? _tabs
            : _tabs.Select(t => (Tab: t, Score: Score(t, q)))
                   .Where(x => x.Score > 0)
                   .OrderByDescending(x => x.Score)
                   .Select(x => x.Tab)
                   .ToList();
        Results.ItemsSource = matches;
        EmptyText.Visibility = matches.Count == 0 && _tabs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (matches.Count > 0) Results.SelectedIndex = 0;
    }

    /// Words found in the title or host score highest, then letters in order.
    static int Score(Tab tab, string query)
    {
        var title = tab.DisplayTitle;
        var host = tab.Host;
        if (title.StartsWith(query, StringComparison.OrdinalIgnoreCase)
            || host.StartsWith(query, StringComparison.OrdinalIgnoreCase)) return 4;
        if (title.Contains(query, StringComparison.OrdinalIgnoreCase)
            || host.Contains(query, StringComparison.OrdinalIgnoreCase)) return 3;
        return InOrder(title, query) || InOrder(host, query) ? 1 : 0;
    }

    static bool InOrder(string text, string query)
    {
        int i = 0;
        foreach (var c in text)
            if (i < query.Length && char.ToLowerInvariant(c) == char.ToLowerInvariant(query[i])) i++;
        return i == query.Length;
    }

    void OnQueryKeyDown(object sender, KeyRoutedEventArgs e)
    {
        int count = Results.Items.Count;
        switch (e.Key)
        {
            case VirtualKey.Down when count > 0:
                Results.SelectedIndex = (Results.SelectedIndex + 1) % count;
                Results.ScrollIntoView(Results.SelectedItem);
                e.Handled = true;
                break;
            case VirtualKey.Up when count > 0:
                Results.SelectedIndex = (Results.SelectedIndex - 1 + count) % count;
                Results.ScrollIntoView(Results.SelectedItem);
                e.Handled = true;
                break;
            case VirtualKey.Enter:
                if (Results.SelectedItem is Tab tab) Chosen?.Invoke(tab);
                e.Handled = true;
                break;
            case VirtualKey.Escape:
                Dismissed?.Invoke();
                e.Handled = true;
                break;
        }
    }

    void OnResultClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is Tab tab) Chosen?.Invoke(tab);
    }
}
