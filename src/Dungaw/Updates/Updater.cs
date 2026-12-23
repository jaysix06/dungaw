using Microsoft.UI.Dispatching;
using Velopack;
using Velopack.Sources;

namespace Dungaw.Updates;

/// Keeps an installed Dungaw current, quietly: each time the app opens, and
/// once a day while it stays open, it asks GitHub for a newer release, downloads
/// it in the background, and has it take over the next time the app starts. Nothing
/// restarts on its own; the banner (MainWindowUpdates) and Settings offer a restart.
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
    /// The newer version a check found, on its way, here, or stopped halfway; null for none.
    public string? FoundVersion { get; private set; }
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
        _firstCheck.Interval = TimeSpan.FromSeconds(3);
        _firstCheck.IsRepeating = false;
        _firstCheck.Tick += (_, _) => _ = CheckAsync(evenIfRecent: true);
    }

    public bool IsInstalled => _manager.IsInstalled;

    public string CurrentVersion =>
        _manager.CurrentVersion?.ToString()
        ?? typeof(Updater).Assembly.GetName().Version?.ToString(3) ?? "dev";

    public void Start()
    {
        if (Environment.GetEnvironmentVariable("DUNGAW_UPDATE_BANNER") is { Length: > 0 } pretend) { _ = PretendAsync(pretend); return; }
        if (!_manager.IsInstalled) { Set(UpdateState.NotInstalled); return; }
        if (_manager.UpdatePendingRestart is { } pending)
        {
            FoundVersion = ReadyVersion = pending.Version.ToString();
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
            if (update is null) { FoundVersion = null; Set(UpdateState.UpToDate); return; }
            FoundVersion = update.TargetFullRelease.Version.ToString();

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

    /// For whoever is working on the banner: a copy run from a build folder never
    /// finds an update, so DUNGAW_UPDATE_BANNER has it go through one that isn't
    /// there. "failed" stops it halfway.
    async Task PretendAsync(string how)
    {
        Set(UpdateState.UpToDate);
        await Task.Delay(_firstCheck.Interval);
        FoundVersion = "9.9.9";
        for (Progress = 0; Progress < 100; Progress += 4)
        {
            Set(UpdateState.Downloading);
            await Task.Delay(160);
            if (how == "failed" && Progress > 40) { Set(UpdateState.Failed); return; }
        }
        ReadyVersion = FoundVersion;
        Set(UpdateState.Ready);
    }

    /// One line per check in updates.log in the data folder; never sent anywhere.
    void Log(string message)
    {
        try
        {
            File.AppendAllText(AppInfo.PathFor("updates.log"),
                $"{Words.Stamp(DateTime.Now)}  {CurrentVersion}  {message}{Environment.NewLine}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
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
