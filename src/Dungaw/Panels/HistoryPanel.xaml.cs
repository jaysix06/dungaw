using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Dungaw.Store;
using Windows.System;

namespace Dungaw;

public sealed record HistoryRow(string Url, string Title, string Address, string When);

/// Ctrl+Y: every page you've been to, newest first, searchable.
public sealed partial class HistoryPanel : UserControl
{
    const int Shown = 400;

    public History? History { get; set; }
    public event Action<string>? OpenRequested;
    public event Action? Dismissed;

    public HistoryPanel()
    {
        InitializeComponent();
        Look.Selection.BoldSelected(Results);
    }

    public void Open()
    {
        Query.Text = "";
        Refresh();
        Visibility = Visibility.Visible;
        DispatcherQueue.TryEnqueue(() => Query.Focus(FocusState.Programmatic));
    }

    void OnQueryChanged(object sender, TextChangedEventArgs e) => Refresh();

    void Refresh()
    {
        if (History is null) return;
        var words = Query.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var now = DateTime.UtcNow;
        var matching = History.Visits
            .Where(v => words.All(w => v.Title.Contains(w, StringComparison.OrdinalIgnoreCase)
                                    || v.Url.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(v => v.LastVisit)
            .ToList();
        Results.ItemsSource = matching.Take(Shown)
            .Select(v => new HistoryRow(v.Url, v.Title.Length > 0 ? v.Title : History.Bare(v.Url),
                History.Bare(v.Url), When(v.LastVisit, now)))
            .ToList();
        CountText.Text = matching.Count switch
        {
            0 => "No pages",
            1 => "1 page",
            var n when n > Shown => $"{n:N0} pages, newest {Shown} shown",
            var n => $"{n:N0} pages",
        };
    }

    static string When(DateTime utc, DateTime now)
    {
        var local = utc.ToLocalTime();
        var today = now.ToLocalTime().Date;
        if (local.Date == today) return local.ToString("t");
        if (local.Date == today.AddDays(-1)) return "Yesterday";
        return local.Year == today.Year ? local.ToString("d MMM") : local.ToString("d MMM yyyy");
    }

    void OnResultClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is HistoryRow row) OpenRequested?.Invoke(row.Url);
    }

    void OnRemoveClick(object sender, RoutedEventArgs e) => RemoveSelected();

    void RemoveSelected()
    {
        if (Results.SelectedItem is not HistoryRow row || History is null) return;
        int index = Results.SelectedIndex;
        History.Remove(row.Url);
        Refresh();
        if (Results.Items.Count > 0) Results.SelectedIndex = Math.Min(index, Results.Items.Count - 1);
    }

    void OnClearClick(object sender, RoutedEventArgs e)
    {
        History?.Clear();
        ClearFlyout.Hide();
        Refresh();
    }

    void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Escape:
                Dismissed?.Invoke();
                e.Handled = true;
                break;
            case VirtualKey.Delete when Results.SelectedItem is not null && e.OriginalSource is not TextBox:
                RemoveSelected();
                e.Handled = true;
                break;
            case VirtualKey.Down when e.OriginalSource is TextBox && Results.Items.Count > 0:
                Results.SelectedIndex = 0;
                (Results.ContainerFromIndex(0) as ListViewItem)?.Focus(FocusState.Keyboard);
                e.Handled = true;
                break;
            case VirtualKey.Enter when e.OriginalSource is TextBox && Results.Items.Count > 0:
                if (Results.Items[0] is HistoryRow first) OpenRequested?.Invoke(first.Url);
                e.Handled = true;
                break;
            case VirtualKey.Enter when Results.SelectedItem is HistoryRow row:
                OpenRequested?.Invoke(row.Url);
                e.Handled = true;
                break;
        }
    }
}
