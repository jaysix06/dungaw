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
    /// Raised as a tab comes into the row (new, reopened, pinned or unpinned), not
    /// when a space's tabs are swapped in.
    public event Action<Tab>? Added;

    /// The profile of the space in front, which tabs coming into the row take.
    public string ProfileName { get; set; } = Store.SessionState.SharedProfile;
    /// The space in front is private: every tab coming in is private, in its profile.
    public bool PrivateSpace { get; set; }

    public Tab Add(Tab tab, Tab? after = null, bool select = true)
    {
        tab.JoinProfile(ProfileName, PrivateSpace);
        var list = tab.IsPinned ? Pinned : Normal;
        int index = after is not null && !tab.IsPinned && Normal.IndexOf(after) is var i and >= 0
            ? i + 1
            : list.Count;
        Added?.Invoke(tab);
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

    /// If tab is in front, the tab that would take its place on closing comes to the front.
    public void SelectAway(Tab tab)
    {
        if (tab != _selected) return;
        if (Neighbour(tab) is { } next) Select(next);
    }

    /// The tab that takes this one's place when it closes: the next one down, or
    /// the one above if it was last.
    Tab? Neighbour(Tab tab)
    {
        var all = All.ToList();
        int at = all.IndexOf(tab);
        return at < 0 ? null : at + 1 < all.Count ? all[at + 1] : at > 0 ? all[at - 1] : null;
    }

    public void Close(Tab tab)
    {
        var list = tab.IsPinned ? Pinned : Normal;
        int index = list.IndexOf(tab);
        if (index < 0) return;

        if (tab == _selected) Select(Neighbour(tab));
        // Its split partner gets the whole area.
        Unsplit(tab);
        list.RemoveAt(index);
        tab.PropertyChanged -= OnTabChanged;
        // A private tab leaves nothing behind, not even a way back.
        if (!tab.IsPrivate && tab.Url.Length > 0) _closed.Push((tab.Url, tab.Title, tab.IsPinned, index));
        Closed?.Invoke(tab);
        Changed?.Invoke();
    }

    /// Takes a tab out of the row without closing it (it's going to another space):
    /// its page view stays, and it isn't offered for reopening.
    public void Detach(Tab tab)
    {
        var list = tab.IsPinned ? Pinned : Normal;
        int index = list.IndexOf(tab);
        if (index < 0) return;
        if (tab == _selected) Select(Neighbour(tab));
        Unsplit(tab);
        list.RemoveAt(index);
        tab.PropertyChanged -= OnTabChanged;
        Changed?.Invoke();
    }

    /// Puts a tab at a place in the row, pinned or not, and brings it to the front:
    /// one already here moves (a dragged tab after its space was left and come
    /// back to), one from another space comes in as it is, page and all.
    public void Attach(Tab tab, bool pinned, int at)
    {
        var from = tab.IsPinned ? Pinned : Normal;
        int was = from.IndexOf(tab);
        var list = pinned ? Pinned : Normal;
        if (was >= 0)
        {
            from.RemoveAt(was);
            if (from == list && was < at) at--;
        }
        else
        {
            tab.PropertyChanged += OnTabChanged;
            Added?.Invoke(tab);
        }
        tab.IsPinned = pinned;
        list.Insert(Math.Clamp(at, 0, list.Count), tab);
        if (!pinned && tab.Partner is { IsPinned: false } other)
        {
            var (left, right) = tab.IsSplitLeft ? (tab, other) : (other, tab);
            KeepTogether(Normal, left, right);
        }
        Select(tab);
        Changed?.Invoke();
    }

    public Tab? ReopenClosed()
    {
        if (_closed.Count == 0) return null;
        var (url, title, pinned, index) = _closed.Pop();
        var tab = new Tab(url, title, pinned, PrivateSpace, ProfileName);
        var list = pinned ? Pinned : Normal;
        Added?.Invoke(tab);
        list.Insert(Math.Min(index, list.Count), tab);
        tab.PropertyChanged += OnTabChanged;
        Select(tab);
        Changed?.Invoke();
        return tab;
    }

    /// Pins or unpins a tab: at the end of the pinned ones or the top of the
    /// others, or at a place it was dropped.
    public void SetPinned(Tab tab, bool pinned, int at = -1)
    {
        if (tab.IsPinned == pinned) return;
        (pinned ? Normal : Pinned).Remove(tab);
        tab.IsPinned = pinned;
        var list = pinned ? Pinned : Normal;
        int index = at >= 0 ? Math.Min(at, list.Count) : pinned ? list.Count : 0;
        Added?.Invoke(tab);
        list.Insert(index, tab);
        // Half of a split back in the list beside its other half: one box again.
        if (!pinned && tab.Partner is { IsPinned: false } other)
        {
            var (left, right) = tab.IsSplitLeft ? (tab, other) : (other, tab);
            KeepTogether(Normal, left, right);
        }
        Changed?.Invoke();
    }

    /// Called after the user drags a tab to a new place in either list.
    public void Reordered() => Changed?.Invoke();

    /// Swaps in another space's tabs. Nothing is closed: the tabs going out keep
    /// their page views, and come back as they were.
    public void Load(IEnumerable<Tab> pinned, IEnumerable<Tab> normal, Tab? selected)
    {
        foreach (var t in All) t.PropertyChanged -= OnTabChanged;
        if (_selected is not null) _selected.IsSelected = false;
        _selected = null;
        Pinned.Clear();
        Normal.Clear();
        foreach (var t in pinned) { Pinned.Add(t); t.PropertyChanged += OnTabChanged; }
        foreach (var t in normal) { Normal.Add(t); t.PropertyChanged += OnTabChanged; }
        var choose = selected is not null && All.Contains(selected) ? selected : All.FirstOrDefault();
        if (choose is null) SelectedChanged?.Invoke(null);
        else Select(choose);
        Changed?.Invoke();
    }

    public (List<Tab> Pinned, List<Tab> Normal, Tab? Selected) Snapshot() =>
        (Pinned.ToList(), Normal.ToList(), _selected);

    // ------------------------------------------------------------ split view

    /// Shows two tabs side by side: left in the left pane, right in the right.
    public void Split(Tab left, Tab right, double ratio = 0.5)
    {
        if (left == right) return;
        Unsplit(left);
        Unsplit(right);
        Pair(left, right, ratio);
        KeepTogether(Normal, left, right);
        Changed?.Invoke();
    }

    /// The two halves change sides.
    public void Swap(Tab tab)
    {
        if (tab.Partner is not { } other) return;
        tab.IsSplitLeft = !tab.IsSplitLeft;
        other.IsSplitLeft = !tab.IsSplitLeft;
        var (left, right) = tab.IsSplitLeft ? (tab, other) : (other, tab);
        KeepTogether(Normal, left, right);
        Changed?.Invoke();
    }

    /// Puts a pair's right half just below its left one in list, so the sidebar
    /// shows them as one box.
    public static void KeepTogether(IList<Tab> list, Tab left, Tab right)
    {
        int l = list.IndexOf(left), r = list.IndexOf(right);
        if (l < 0 || r < 0 || r == l + 1) return;
        if (list is ObservableCollection<Tab> live) { live.Move(r, r > l ? l + 1 : l); return; }
        list.RemoveAt(r);
        list.Insert(list.IndexOf(left) + 1, right);
    }

    /// After a drag in the list: a pair stays together, following the half that was
    /// moved (a tab dropped between two halves ends up outside them).
    public void Regroup(Tab? moved)
    {
        if (moved is { Partner: { } p } && Normal.Contains(moved))
        {
            var (left, right) = moved.IsSplitLeft ? (moved, p) : (p, moved);
            if (moved == left) KeepTogether(Normal, left, right);
            else
            {
                int l = Normal.IndexOf(left), r = Normal.IndexOf(right);
                if (l >= 0 && r >= 0 && l != r - 1) Normal.Move(l, l < r ? r - 1 : r);
            }
        }
        foreach (var left in Normal.Where(t => t is { IsSplit: true, IsSplitLeft: true }).ToList())
            KeepTogether(Normal, left, left.Partner!);
        Changed?.Invoke();
    }

    /// Makes two tabs a split pair, left and right (also for a saved space's tabs, not loaded yet).
    public static void Pair(Tab left, Tab right, double ratio)
    {
        left.Partner = right;
        right.Partner = left;
        left.IsSplitLeft = true;
        right.IsSplitLeft = false;
        left.SplitRatio = right.SplitRatio = Math.Clamp(ratio, 0.2, 0.8);
    }

    public void Unsplit(Tab tab)
    {
        if (tab.Partner is not { } other) return;
        other.Partner = null;
        tab.Partner = null;
        Changed?.Invoke();
    }
}
