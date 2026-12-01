using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Dungaw.Store;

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
                History.Bare(v.Url), Words.When(v.LastVisit, now)))
            .ToList();
        PanelKeys.ShowEmpty(Results, EmptyText, matching.Count == 0,
            History.Visits.Count == 0 ? "No history yet" : "No pages match");
        CountText.Text = matching.Count > Shown
            ? $"{Words.Count(matching.Count, "page")}, newest {Shown} shown"
            : matching.Count == 0 ? "" : Words.Count(matching.Count, "page");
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

    void OnKeyDown(object sender, KeyRoutedEventArgs e) =>
        PanelKeys.Handle(e, Results, () => Dismissed?.Invoke(),
            open: row => OpenRequested?.Invoke(((HistoryRow)row).Url),
            remove: _ => RemoveSelected());
}
