using Microsoft.UI.Dispatching;
using Velopack;
using Velopack.Sources;

namespace Dungaw.Updates;

public enum UpdateState { NotInstalled, UpToDate, Checking, Downloading, Ready, Failed }

/// Keeps an installed Dungaw current, quietly: each time the app opens, and
/// once a day while it stays open, it asks GitHub for a newer release, downloads
/// it in the background, and has it take over the next time the app starts. Nothing restarts on its own; Settings offers a restart.
///
/// The only request it makes is to the project's GitHub Releases. A copy run
/// from a build folder (not installed) never checks.
public sealed class Updater
{
    public const string ReleasesUrl = "https://github.com/jaysix06/dungaw";
    static readonly TimeSpan CheckEvery = TimeSpan.FromHours(20);

    readonly AppState _state;
    readonly DispatcherQueue _queue;
    readonly UpdateManager _manager;
    readonly DispatcherQueueTimer _timer;
    // Held here: a timer nothing refers to can be collected before it fires.
    readonly DispatcherQueueTimer _firstCheck;
    UpdateInfo? _downloaded;

    public UpdateState State { get; private set; }
    public string? ReadyVersion { get; private set; }
    public int Progress { get; private set; }
    public string? Error { get; private set; }

    /// Raised on the UI thread whenever State changes.
    public event Action? Changed;

    public Updater(AppState state, DispatcherQueue queue)
    {
        _state = state;
        _queue = queue;
        // For testing an update without publishing: point this at a folder vpk wrote.
        var source = Environment.GetEnvironmentVariable("DUNGAW_UPDATE_SOURCE");
        _manager = string.IsNullOrEmpty(source)
            ? new UpdateManager(new GithubSource(ReleasesUrl, null, false, new FastUpdateDownloader()))
            : new UpdateManager(source);

        _timer = queue.CreateTimer();
        _timer.Interval = TimeSpan.FromHours(1);
        _timer.Tick += (_, _) => _ = CheckAsync(evenIfRecent: false);

        _firstCheck = queue.CreateTimer();
        _firstCheck.Interval = TimeSpan.FromSeconds(10);
        _firstCheck.IsRepeating = false;
        _firstCheck.Tick += (_, _) => _ = CheckAsync(evenIfRecent: true);
    }

    public bool IsInstalled => _manager.IsInstalled;

    public string CurrentVersion =>
        _manager.CurrentVersion?.ToString()
        ?? typeof(Updater).Assembly.GetName().Version?.ToString(3) ?? "dev";

    public void Start()
    {
        if (!_manager.IsInstalled) { Set(UpdateState.NotInstalled); return; }
        if (_manager.UpdatePendingRestart is { } pending)
        {
            ReadyVersion = pending.Version.ToString();
            Set(UpdateState.Ready);
            return;
        }
        Set(UpdateState.UpToDate);
        // A look each time the app opens, a moment after (not while it starts),
        // then hourly to see whether a day has passed while it stayed open.
        _firstCheck.Start();
        _timer.Start();
    }

    /// Asks GitHub for a newer version: always when the app has just opened or
    /// Settings asks, otherwise only once a day has passed since the last look.
    public async Task CheckAsync(bool evenIfRecent)
    {
        if (!_manager.IsInstalled || State is UpdateState.Checking or UpdateState.Downloading or UpdateState.Ready)
            return;
        var last = _state.Settings.LastUpdateCheck;
        if (!evenIfRecent && last is { } t && DateTime.UtcNow - t < CheckEvery) return;

        Error = null;
        Set(UpdateState.Checking);
        try
        {
            var update = await _manager.CheckForUpdatesAsync();
            _state.Settings.LastUpdateCheck = DateTime.UtcNow;
            _state.SettingsChanged();
            Log(update is null ? "up to date" : $"found {update.TargetFullRelease.Version}");
            if (update is null) { Set(UpdateState.UpToDate); return; }

            Progress = 0;
            Set(UpdateState.Downloading);
            await _manager.DownloadUpdatesAsync(update, p =>
                _queue.TryEnqueue(() => { Progress = p; Changed?.Invoke(); }));
            _downloaded = update;
            ReadyVersion = update.TargetFullRelease.Version.ToString();
            Log($"downloaded {ReadyVersion}; it takes over at the next launch");
            Set(UpdateState.Ready);
        }
        catch (Exception e)
        {
            // Offline, GitHub unreachable, rate-limited: try again next time.
            Error = e.Message;
            Log("failed: " + e.Message);
            Set(UpdateState.Failed);
        }
    }

    /// One line per check in updates.log in the data folder; never sent anywhere.
    void Log(string message)
    {
        try
        {
            File.AppendAllText(AppInfo.PathFor("updates.log"),
                $"{DateTime.Now:u}  {CurrentVersion}  {message}{Environment.NewLine}");
        }
        catch (IOException) { }
    }

    /// Closes the app, swaps in the downloaded version, and opens it again.
    /// The caller saves tabs and settings first.
    public void RestartToUpdate()
    {
        var target = _downloaded?.TargetFullRelease ?? _manager.UpdatePendingRestart;
        if (target is not null) _manager.ApplyUpdatesAndRestart(target);
    }

    void Set(UpdateState state)
    {
        State = state;
        _queue.TryEnqueue(() => Changed?.Invoke());
    }
}
