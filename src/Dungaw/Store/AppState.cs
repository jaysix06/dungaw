using Microsoft.UI.Dispatching;
using Dungaw.Store;

namespace Dungaw;

/// The app's three files — settings, history, open tabs — loaded at launch and
/// written a moment after they change, so a burst of changes is one write.
public sealed class AppState
{
    static readonly string SettingsPath = AppInfo.PathFor("settings.json");
    static readonly string HistoryPath = AppInfo.PathFor("history.json");
    static readonly string SessionPath = AppInfo.PathFor("session.json");

    public Settings Settings { get; }
    public History History { get; }
    public SessionState Session { get; }

    /// Supplies the current tabs when the session is written.
    public Func<SessionState>? CaptureSession { get; set; }

    readonly DispatcherQueueTimer _timer;
    bool _settingsDirty, _historyDirty, _sessionDirty;

    public AppState(DispatcherQueue queue)
    {
        Settings = JsonStore.Load<Settings>(SettingsPath);
        History = History.FromVisits(JsonStore.Load<List<Visit>>(HistoryPath));
        Session = JsonStore.Load<SessionState>(SessionPath);
        History.Changed += () => MarkDirty(ref _historyDirty);

        _timer = queue.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1.5);
        _timer.IsRepeating = false;
        _timer.Tick += (_, _) => Flush();
    }

    public void SettingsChanged() => MarkDirty(ref _settingsDirty);
    public void SessionChanged() => MarkDirty(ref _sessionDirty);

    void MarkDirty(ref bool flag)
    {
        flag = true;
        _timer.Stop();
        _timer.Start();
    }

    /// Writes whatever changed; also called when the window closes.
    public void Flush()
    {
        _timer.Stop();
        try
        {
            if (_settingsDirty) { JsonStore.Save(SettingsPath, Settings); _settingsDirty = false; }
            if (_historyDirty) { JsonStore.Save(HistoryPath, History.Visits.ToList()); _historyDirty = false; }
            if (_sessionDirty && CaptureSession is not null)
            {
                JsonStore.Save(SessionPath, CaptureSession());
                _sessionDirty = false;
            }
        }
        catch (IOException)
        {
            // Try again at the next change rather than lose the window over a busy file.
        }
    }
}
