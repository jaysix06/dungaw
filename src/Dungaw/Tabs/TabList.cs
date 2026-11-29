using System.Collections.ObjectModel;

namespace Dungaw.Tabs;

/// The row of tabs: pinned ones first, then the rest, and which one is in front.
public sealed class TabList
{
    public ObservableCollection<Tab> Pinned { get; } = [];
    public ObservableCollection<Tab> Normal { get; } = [];

    readonly Stack<(string Url, string Title, bool Pinned, int Index)> _closed = new();

    public IEnumerable<Tab> All => Pinned.Concat(Normal);
    public int Count => Pinned.Count + Normal.Count;

    Tab? _selected;
    public Tab? Selected => _selected;

    /// Raised after the tab in front changes (null when none is left).
    public event Action<Tab?>? SelectedChanged;
    /// Raised after a tab leaves the row, so its page view can go too.
    public event Action<Tab>? Closed;
    /// Raised when the row changes in a way worth saving.
    public event Action? Changed;

    public Tab Add(Tab tab, Tab? after = null, bool select = true)
    {
        var list = tab.IsPinned ? Pinned : Normal;
        int index = after is not null && !tab.IsPinned && Normal.IndexOf(after) is var i and >= 0
            ? i + 1
            : list.Count;
        list.Insert(index, tab);
        tab.PropertyChanged += OnTabChanged;
        if (select || _selected is null) Select(tab);
        Changed?.Invoke();
        return tab;
    }

    void OnTabChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Tab.Url) or nameof(Tab.Title)) Changed?.Invoke();
    }

    public void Select(Tab? tab)
    {
        if (tab == _selected) return;
        if (_selected is not null) _selected.IsSelected = false;
        _selected = tab;
        if (tab is not null) tab.IsSelected = true;
        SelectedChanged?.Invoke(tab);
        Changed?.Invoke();
    }

    public void SelectIndex(int index)
    {
        var all = All.ToList();
        if (all.Count == 0) return;
        Select(all[Math.Clamp(index, 0, all.Count - 1)]);
    }

    public void SelectLast() => SelectIndex(Count - 1);

    /// Ctrl+Tab and Ctrl+Shift+Tab, walking round the row.
    public void SelectNext(int step)
    {
        var all = All.ToList();
        if (all.Count < 2 || _selected is null) return;
        int i = all.IndexOf(_selected);
        Select(all[((i + step) % all.Count + all.Count) % all.Count]);
    }

    public void Close(Tab tab)
    {
        var list = tab.IsPinned ? Pinned : Normal;
        int index = list.IndexOf(tab);
        if (index < 0) return;

        if (tab == _selected)
        {
            // The next tab down takes its place; the one above if it was last.
            var all = All.ToList();
            int at = all.IndexOf(tab);
            Tab? next = at + 1 < all.Count ? all[at + 1] : at > 0 ? all[at - 1] : null;
            Select(next);
        }
        list.RemoveAt(index);
        tab.PropertyChanged -= OnTabChanged;
        // A private tab leaves nothing behind, not even a way back.
        if (!tab.IsPrivate && tab.Url.Length > 0) _closed.Push((tab.Url, tab.Title, tab.IsPinned, index));
        Closed?.Invoke(tab);
        Changed?.Invoke();
    }

    public Tab? ReopenClosed()
    {
        if (_closed.Count == 0) return null;
        var (url, title, pinned, index) = _closed.Pop();
        var tab = new Tab(url, title, pinned);
        var list = pinned ? Pinned : Normal;
        list.Insert(Math.Min(index, list.Count), tab);
        tab.PropertyChanged += OnTabChanged;
        Select(tab);
        Changed?.Invoke();
        return tab;
    }

    public void SetPinned(Tab tab, bool pinned)
    {
        if (tab.IsPinned == pinned) return;
        (pinned ? Normal : Pinned).Remove(tab);
        tab.IsPinned = pinned;
        if (pinned) Pinned.Add(tab); else Normal.Insert(0, tab);
        Changed?.Invoke();
    }

    /// Called after the user drags a tab to a new place in either list.
    public void Reordered() => Changed?.Invoke();
}
