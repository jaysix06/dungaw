using System.Collections.ObjectModel;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Dungaw.Look;
using Dungaw.Store;
using Dungaw.Tabs;

namespace Dungaw;

/// One page in the history panel.
public sealed class HistoryRow(string url, string title, string address, string time, ImageSource? icon)
{
    public string Url { get; } = url;
    public string Title { get; } = title;
    public string Address { get; } = address;
    public string Time { get; } = time;
    public ImageSource? Icon { get; } = icon;
    public bool HasIcon => Icon is not null;
    public bool ShowLetter => Icon is null;
    public string Letter => Tab.LetterOf(Domains.WithoutWww(Domains.HostOf(Url)));
    public string Host => Domains.HostOf(Url);
}

/// One day of it, under its heading ("Today", "Yesterday", "Monday, 23 November").
public sealed partial class HistoryDay(string name, IEnumerable<HistoryRow> rows) : ObservableCollection<HistoryRow>(rows)
{
    public string Name { get; } = name;
}

/// Ctrl+Y: every page you've been to, by day, newest first, searchable. Any row
/// can be removed on its own (its button, Delete, or right-click).
public sealed partial class HistoryPanel : UserControl
{
    const int Shown = 400;

    public History? History { get; set; }
    public event Action<string>? OpenRequested;
    /// Open in a new tab, behind the one in front.
    public event Action<string>? OpenInBackgroundRequested;
    public event Action? Dismissed;

    readonly ObservableCollection<HistoryDay> _days = [];
    int _matching;
    /// Up to 400 rows are made again for each search: once typing pauses, not at every letter.
    readonly Look.Debounce _search;

    public HistoryPanel()
    {
        InitializeComponent();
        Look.GlassLook.Dress(ClearFlyout);
        Selection.BoldSelected(Results);
        Look.Mica.Headings(Results);
        _search = new Look.Debounce(DispatcherQueue, 120, Refresh);
        Days.Source = _days;
        Results.ItemsSource = Days.View;
    }

    public void Open()
    {
        Query.Text = "";
        Refresh();
        Visibility = Visibility.Visible;
        DispatcherQueue.TryEnqueue(() => Query.Focus(FocusState.Programmatic));
    }

    void OnQueryChanged(object sender, TextChangedEventArgs e) => _search.Poke();

    void Refresh()
    {
        if (History is null) return;
        var words = Query.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var matching = History.Visits
            .Where(v => words.All(w => v.Title.Contains(w, StringComparison.OrdinalIgnoreCase)
                                    || v.Url.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(v => v.LastVisit)
            .ToList();
        _matching = matching.Count;
        var today = DateTime.Now.Date;
        var icons = new Dictionary<string, ImageSource?>();
        ImageSource? IconFor(string host) => icons.TryGetValue(host, out var known) ? known : icons[host] = IconCache.Load(host);
        _days.Clear();
        foreach (var day in matching.Take(Shown).GroupBy(v => v.LastVisit.ToLocalTime().Date))
            _days.Add(new HistoryDay(Words.Day(day.Key, today), day.Select(v => new HistoryRow(
                v.Url, v.Title.Length > 0 ? v.Title : History.Bare(v.Url), History.Bare(v.Url),
                v.LastVisit.ToLocalTime().ToString("t", CultureInfo.CurrentCulture), IconFor(Domains.HostOf(v.Url))))));
        ShowCount();
    }

    void ShowCount()
    {
        PanelKeys.ShowEmpty(Results, EmptyText, _matching == 0,
            History?.Visits.Count == 0 ? "No history yet" : "No pages match");
        CountText.Text = _matching > Shown
            ? $"{Words.Count(_matching, "page")}, newest {Shown} shown"
            : _matching == 0 ? "" : Words.Count(_matching, "page");
    }

    // Each row's remove button shows under the pointer or with the keyboard on the row.
    void OnRowChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue || args.ItemContainer is not SelectorItem item || item.ContentTemplateRoot is not { } root) return;
        if (HoverReveal.Find<Button>(root, "reveal") is { } remove) HoverReveal.Attach(item, remove);
        Motion.Rest(root);
    }

    void OnResultClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is HistoryRow row) OpenRequested?.Invoke(row.Url);
    }

    void OnRemoveRowClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is HistoryRow row) Remove(row);
    }

    /// The row fades and slides away, then goes; the rows below move up into its place.
    async void Remove(HistoryRow row)
    {
        if (History is null) return;
        bool selected = Results.SelectedItem == row;
        int index = Results.SelectedIndex;
        if (Results.ContainerFromItem(row) is SelectorItem { ContentTemplateRoot: UIElement root })
            await Motion.SlideOut(root, 24, 0, Motion.Exit);
        History.Remove(row.Url);
        Take(row);
        // The keyboard stays in the list, on the row that took its place.
        if (selected && Results.Items.Count > 0)
        {
            Results.SelectedIndex = Math.Min(index, Results.Items.Count - 1);
            (Results.ContainerFromIndex(Results.SelectedIndex) as ListViewItem)?.Focus(FocusState.Keyboard);
        }
    }

    /// Takes row out of its day (and the day out, once it's empty).
    void Take(HistoryRow row)
    {
        var day = _days.FirstOrDefault(d => d.Contains(row));
        if (day is null) return;
        day.Remove(row);
        if (day.Count == 0) _days.Remove(day);
        _matching--;
        ShowCount();
    }

    void RemoveSite(HistoryRow row)
    {
        if (History is null) return;
        var site = Domains.Site(row.Host);
        History.RemoveSite(row.Host);
        foreach (var gone in _days.SelectMany(d => d).Where(r => Domains.Site(r.Host) == site).ToList()) Take(gone);
    }

    void OnRowRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement element || element.DataContext is not HistoryRow row) return;
        var menu = Look.GlassLook.Dress(new MenuFlyout());
        void Item(string text, string glyph, Action click)
        {
            var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
            item.Click += (_, _) => click();
            menu.Items.Add(item);
        }
        Item("Open", "", () => OpenRequested?.Invoke(row.Url));
        Item("Open in new tab", "", () => OpenInBackgroundRequested?.Invoke(row.Url));
        Item("Copy address", "", () =>
        {
            var package = new DataPackage();
            package.SetText(row.Url);
            Clipboard.SetContent(package);
        });
        menu.Items.Add(new MenuFlyoutSeparator());
        Item("Remove from history", "", () => Remove(row));
        var site = Domains.Site(row.Host);
        if (site.Length > 0) Item($"Remove everything from {site}", "", () => RemoveSite(row));
        menu.ShowAt(element, e.GetPosition(element));
        e.Handled = true;
    }

    /// How far back Clear history goes; today at first, the least to lose.
    HistoryPeriod _clearPeriod = HistoryPeriod.Today;
    static readonly string[] PeriodNames = ["Today", "This week", "This month", "All time"];

    DateTime ClearFrom() => History.Since(_clearPeriod, DateTime.Now, CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek);

    void OnClearOpening(object? sender, object e)
    {
        _clearPeriod = HistoryPeriod.Today;
        ClearPeriodSlot.Child = Segmented.Make(PeriodNames, (int)_clearPeriod, i =>
        {
            _clearPeriod = (HistoryPeriod)i;
            ShowClearSummary();
        });
        ShowClearSummary();
    }

    /// What the button will take, in words, before it's pressed.
    void ShowClearSummary()
    {
        int count = History?.CountSince(ClearFrom()) ?? 0;
        string when = _clearPeriod switch
        {
            HistoryPeriod.Today => "visited today",
            HistoryPeriod.Week => "visited this week",
            HistoryPeriod.Month => "visited this month",
            _ => "in history",
        };
        ClearSummary.Text = count == 0
            ? $"No pages {when}."
            : $"Removes {Words.Count(count, "page")} {when}. This can't be undone.";
        ClearButton.IsEnabled = count > 0;
    }

    void OnClearClick(object sender, RoutedEventArgs e)
    {
        if (History is null) return;
        if (_clearPeriod == HistoryPeriod.All) History.Clear();
        else History.RemoveSince(ClearFrom());
        ClearFlyout.Hide();
        Refresh();
    }

    void OnKeyDown(object sender, KeyRoutedEventArgs e) =>
        PanelKeys.Handle(e, Results, () => Dismissed?.Invoke(),
            open: row => OpenRequested?.Invoke(((HistoryRow)row).Url),
            remove: row => Remove((HistoryRow)row));
}
