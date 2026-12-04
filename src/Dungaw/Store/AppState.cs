using Microsoft.UI.Dispatching;
using Dungaw.Store;

namespace Dungaw;

/// The app's files (settings, history, open tabs, bookmarks, sites, hidden elements), loaded at
/// launch and written a moment after they change, so a burst of changes is one write.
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

    readonly Look.Debounce _save;
    bool _settingsDirty, _historyDirty, _sessionDirty, _hiddenDirty, _bookmarksDirty, _sitesDirty;

    /// No settings file yet: Dungaw's first launch on this computer (or in this profile).
    public bool FirstRun { get; }

    public AppState(DispatcherQueue queue)
    {
        FirstRun = !File.Exists(SettingsPath);
        Settings = JsonStore.Load(SettingsPath, StoreJson.Default.Settings);
        History = History.FromVisits(JsonStore.Load(HistoryPath, StoreJson.Default.ListVisit));
        Session = JsonStore.Load(SessionPath, StoreJson.Default.SessionState);
        Hidden = new HiddenElements(JsonStore.Load(HiddenPath, StoreJson.Default.DictionaryStringListHiddenEntry));
        History.Changed += () => MarkDirty(ref _historyDirty);
        Hidden.Changed += () => MarkDirty(ref _hiddenDirty);
        Bookmarks = new Bookmarks(JsonStore.Load(BookmarksPath, StoreJson.Default.ListBookmark));
        Bookmarks.Changed += () => MarkDirty(ref _bookmarksDirty);
        Sites = new Sites(JsonStore.Load(SitesPath, StoreJson.Default.DictionaryStringSitePrefs));
        Sites.Changed += () => MarkDirty(ref _sitesDirty);

        _save = new Look.Debounce(queue, 1500, Flush);
    }

    public void SettingsChanged() => MarkDirty(ref _settingsDirty);
    public void SessionChanged() => MarkDirty(ref _sessionDirty);

    void MarkDirty(ref bool flag)
    {
        flag = true;
        _save.Poke();
    }

    /// Writes whatever changed; also called when the window closes.
    public void Flush()
    {
        _save.Cancel();
        try
        {
            if (_settingsDirty) { JsonStore.Save(SettingsPath, Settings, StoreJson.Default.Settings); _settingsDirty = false; }
            if (_historyDirty) { JsonStore.Save(HistoryPath, History.Visits.ToList(), StoreJson.Default.ListVisit); _historyDirty = false; }
            if (_hiddenDirty) { JsonStore.Save(HiddenPath, Hidden.Snapshot(), StoreJson.Default.DictionaryStringListHiddenEntry); _hiddenDirty = false; }
            if (_bookmarksDirty) { JsonStore.Save(BookmarksPath, Bookmarks.All.ToList(), StoreJson.Default.ListBookmark); _bookmarksDirty = false; }
            if (_sitesDirty) { JsonStore.Save(SitesPath, Sites.Snapshot(), StoreJson.Default.DictionaryStringSitePrefs); _sitesDirty = false; }
            if (_sessionDirty && CaptureSession is not null)
            {
                JsonStore.Save(SessionPath, CaptureSession(), StoreJson.Default.SessionState);
                _sessionDirty = false;
            }
        }
        catch (IOException)
        {
            // Try again at the next change rather than lose the window over a busy file.
        }
    }
}
