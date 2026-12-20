using Microsoft.UI.Dispatching;
using Dungaw.Store;

namespace Dungaw;

/// The app's files (settings, history, open tabs, bookmarks, sites, hidden elements), loaded at
/// launch and written a moment after they change, so a burst of changes is one write.
/// History, which every page changes and which is written whole, waits longer.
///
/// What's written is taken on the UI thread (where everything changes), but the
/// larger files (history: up to 20,000 visits, several megabytes) are turned
/// into JSON and written on another thread, so a page load never waits on a save.
public sealed class AppState
{
    static readonly string SettingsPath = AppInfo.PathFor("settings.json");
    static readonly string HistoryPath = AppInfo.PathFor("history.json");
    static readonly string SessionPath = AppInfo.PathFor("session.json");
    static readonly string HiddenPath = AppInfo.PathFor("hidden.json");
    static readonly string BookmarksPath = AppInfo.PathFor("bookmarks.json");
    static readonly string SitesPath = AppInfo.PathFor("sites.json");

    public Settings Settings { get; }
    public History History { get; }
    public SessionState Session { get; }
    public HiddenElements Hidden { get; }
    public Bookmarks Bookmarks { get; }
    public Sites Sites { get; }

    /// Supplies the current tabs when the session is written.
    public Func<SessionState>? CaptureSession { get; set; }

    [Flags]
    enum Files { None = 0, Settings = 1, History = 2, Session = 4, Hidden = 8, Bookmarks = 16, Sites = 32 }

    /// One file to write: its JSON made on the writing thread, from a copy taken on this one.
    readonly record struct Write(Files File, string Path, Func<byte[]> Json);

    readonly DispatcherQueue _queue;
    readonly Look.Debounce _save;
    readonly DispatcherQueueTimer _saveHistory;
    Files _dirty;
    /// The writes in flight, one after another, so an older copy never lands after a newer one.
    Task _writing = Task.CompletedTask;

    /// No settings file yet: Dungaw's first launch on this computer (or in this profile).
    public bool FirstRun { get; }

    /// What couldn't be read at launch, to say so once the window is up.
    public LoadReport LoadReport { get; } = new();

    T Load<T>(string path, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type, string what) where T : new()
    {
        var value = JsonStore.Load(path, type, out var outcome);
        LoadReport.Add(what, outcome);
        if (outcome != LoadOutcome.Fine) App.Debug($"{Path.GetFileName(path)} couldn't be read: {outcome}");
        return value;
    }

    public AppState(DispatcherQueue queue)
    {
        _queue = queue;
        FirstRun = !File.Exists(SettingsPath);
        Settings = Load(SettingsPath, StoreJson.Default.Settings, "settings");
        History = History.FromVisits(Load(HistoryPath, StoreJson.Default.ListVisit, "history"));
        Session = Load(SessionPath, StoreJson.Default.SessionState, "open tabs");
        Hidden = new HiddenElements(Load(HiddenPath, StoreJson.Default.DictionaryStringListHiddenEntry, "hidden elements"));
        _visits = History.Visits.Count;
        History.Changed += HistoryChanged;
        Hidden.Changed += () => MarkDirty(Files.Hidden);
        Bookmarks = new Bookmarks(Load(BookmarksPath, StoreJson.Default.ListBookmark, "bookmarks"));
        Bookmarks.Changed += () => MarkDirty(Files.Bookmarks);
        Sites = new Sites(Load(SitesPath, StoreJson.Default.DictionaryStringSitePrefs, "site choices"));
        Sites.Changed += () => MarkDirty(Files.Sites);

        _save = new Look.Debounce(queue, 1500, () => SaveInBackground(~Files.History));
        _saveHistory = queue.CreateTimer();
        _saveHistory.Interval = TimeSpan.FromSeconds(20);
        _saveHistory.IsRepeating = false;
        _saveHistory.Tick += (_, _) => SaveInBackground(Files.History);
        if (Settings.Upgrade()) SettingsChanged();
    }

    public void SettingsChanged() => MarkDirty(Files.Settings);
    public void SessionChanged() => MarkDirty(Files.Session);

    void MarkDirty(Files files)
    {
        _dirty |= files;
        _save.Poke();
    }

    /// How many pages history had at its last change.
    int _visits;

    /// A page added is written within 20 seconds of the first one since the last write
    /// (not put off by each new page, as _save is). Pages taken out are gone from the disk at once.
    void HistoryChanged()
    {
        _dirty |= Files.History;
        int before = _visits;
        _visits = History.Visits.Count;
        if (_visits < before) SaveInBackground(Files.History);
        else if (!_saveHistory.IsRunning) _saveHistory.Start();
    }

    /// What changed among files, written on another thread.
    void SaveInBackground(Files files)
    {
        var writes = TakeWrites(files);
        if (writes.Count == 0) return;
        _writing = _writing.ContinueWith(_ =>
        {
            var failed = WriteAll(writes);
            // A busy file: tried again at the next change rather than lost.
            if (failed != Files.None) _queue.TryEnqueue(() => _dirty |= failed);
        }, TaskScheduler.Default);
    }

    /// Writes whatever changed, now, once any write in flight is done; called when the window closes.
    public void Flush()
    {
        _save.Cancel();
        _saveHistory.Stop();
        var writes = TakeWrites(~Files.None);
        _writing.Wait();
        _dirty |= WriteAll(writes);
    }

    /// What changed, as copies the writing thread can turn into JSON while this
    /// one carries on. The small files are made into JSON here and now, since
    /// their objects are the live ones; history and the session are fresh copies.
    List<Write> TakeWrites(Files files)
    {
        var writes = new List<Write>();
        var dirty = _dirty & files;
        _dirty &= ~files;
        if ((dirty & Files.Settings) != 0)
            writes.Add(Now(Files.Settings, SettingsPath, JsonStore.Serialize(Settings, StoreJson.Default.Settings)));
        if ((dirty & Files.History) != 0)
        {
            var visits = History.Visits
                .Select(v => new Visit { Url = v.Url, Title = v.Title, Count = v.Count, LastVisit = v.LastVisit })
                .ToList();
            writes.Add(new(Files.History, HistoryPath, () => JsonStore.Serialize(visits, StoreJson.Default.ListVisit)));
        }
        if ((dirty & Files.Hidden) != 0)
            writes.Add(Now(Files.Hidden, HiddenPath, JsonStore.Serialize(Hidden.Snapshot(), StoreJson.Default.DictionaryStringListHiddenEntry)));
        if ((dirty & Files.Bookmarks) != 0)
            writes.Add(Now(Files.Bookmarks, BookmarksPath, JsonStore.Serialize(Bookmarks.All.ToList(), StoreJson.Default.ListBookmark)));
        if ((dirty & Files.Sites) != 0)
            writes.Add(Now(Files.Sites, SitesPath, JsonStore.Serialize(Sites.Snapshot(), StoreJson.Default.DictionaryStringSitePrefs)));
        if ((dirty & Files.Session) != 0)
        {
            if (CaptureSession is null) _dirty |= Files.Session;
            else
            {
                var session = CaptureSession();
                writes.Add(new(Files.Session, SessionPath, () => JsonStore.Serialize(session, StoreJson.Default.SessionState)));
            }
        }
        return writes;
    }

    static Write Now(Files file, string path, byte[] json) => new(file, path, () => json);

    /// Writes each file whole; which couldn't be written.
    static Files WriteAll(List<Write> writes)
    {
        var failed = Files.None;
        foreach (var w in writes)
        {
            try { JsonStore.WriteAtomic(w.Path, w.Json()); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failed |= w.File; }
        }
        return failed;
    }
}
