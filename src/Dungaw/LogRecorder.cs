using System.Diagnostics;

namespace Dungaw;

/// Settings › Advanced › Record a log: for a problem that doesn't close Dungaw.
/// While it records, everything Dungaw notes down (App.Debug, which otherwise
/// writes only with DUNGAW_DEBUG set), every error it meets and gets past,
/// pages that fail to load or whose engine stops, and how much memory it holds
/// goes into a file of its own in the data folder's logs, for a tester to send
/// with a bug report. It stays on this computer; it stops when asked, when
/// Dungaw closes, or when the file reaches its limit.
static class LogRecorder
{
    /// So one left running for days doesn't fill the disk.
    const long Limit = 20L * 1024 * 1024;

    static readonly Lock Gate = new();
    static StreamWriter? _file;
    static readonly Dictionary<string, int> _errorsSeen = [];
    static CancellationTokenSource? _memory;
    static long _written;
    static Stopwatch? _clock;

    public static bool Recording { get { lock (Gate) return _file is not null; } }

    /// The file being recorded, or the last one recorded.
    public static string? FilePath { get; private set; }

    /// How long it has been recording.
    public static TimeSpan Elapsed => _clock?.Elapsed ?? TimeSpan.Zero;

    /// Started or stopped (from any thread: by the limit, on a write).
    public static event Action? Changed;

    public static string Folder => AppInfo.PathFor("logs");

    /// The file starts with what the log is read against: which Dungaw, which
    /// Windows, the screen's scale and how the window looks.
    public static void Start(string about)
    {
        lock (Gate)
        {
            if (_file is not null) return;
            Directory.CreateDirectory(Folder);
            FilePath = Path.Combine(Folder, $"dungaw-log-{DateTime.Now:yyyy-MM-dd-HHmmss}.txt");
            _file = new StreamWriter(FilePath, append: false) { AutoFlush = true };
            _written = 0;
            _errorsSeen.Clear();
            _clock = Stopwatch.StartNew();
            Put($"Dungaw {AppInfo.Version}  {Environment.OSVersion.VersionString}  {(Environment.Is64BitProcess ? "x64" : "x86")}  " +
                $"{Words.Stamp(DateTime.Now)}");
            Put(about);
            Put("");
        }
        AppDomain.CurrentDomain.FirstChanceException += OnError;
        _memory = new CancellationTokenSource();
        _ = NoteMemoryAsync(_memory.Token);
        Note("recording started");
        Changed?.Invoke();
    }

    public static void Stop(string why = "stopped")
    {
        AppDomain.CurrentDomain.FirstChanceException -= OnError;
        _memory?.Cancel();
        _memory = null;
        lock (Gate)
        {
            if (_file is null) return;
            NoteMemory();
            Put($"{Stamp()} recording {why} after {Elapsed:h\\:mm\\:ss}");
            Put("");
            Put("Errors met while recording:");
            if (_errorsSeen.Count == 0) Put("  none");
            foreach (var (error, times) in _errorsSeen.OrderByDescending(p => p.Value)) Put($"  {times}x  {error}");
            _file.Dispose();
            _file = null;
            _clock?.Stop();
        }
        Changed?.Invoke();
    }

    /// A line, while recording (App.Debug sends everything here).
    public static void Note(string message)
    {
        bool full;
        lock (Gate)
        {
            if (_file is null) return;
            Put($"{Stamp()} {message}");
            full = _written > Limit;
        }
        if (full) Stop("stopped at its limit of 20 MB");
    }

    /// Something that went wrong and was written to crash.log: the whole of it.
    public static void NoteCrash(Exception e, bool closing)
    {
        Note((closing ? "CLOSING on " : "PROBLEM ") + e);
        if (closing) Stop("ended: Dungaw closed on a problem");
    }

    /// Every error thrown while recording, where it was thrown (most are caught
    /// and gone past; the ones that come again and again are the clue). Each
    /// kind is written once in full, then only counted.
    static void OnError(object? sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs e)
    {
        // Writing the log itself can't be one: that would come round again.
        if (e.Exception is IOException && t_inPut) return;
        if (t_inError) return;
        t_inError = true;
        try
        {
            var key = $"{e.Exception.GetType().Name}: {FirstLine(e.Exception.Message)}";
            bool first;
            lock (Gate)
            {
                if (_file is null) return;
                first = !_errorsSeen.TryGetValue(key, out int times);
                _errorsSeen[key] = times + 1;
            }
            // Where it came from: thrown, it hasn't a trace of its own yet. Only
            // Dungaw's own steps, the nearest first: the engine's and .NET's say little.
            if (first) Note($"error: {key}{Where()}");
        }
        finally { t_inError = false; }
    }

    [ThreadStatic] static bool t_inError;

    static string Where()
    {
        var steps = new StackTrace(3, false).ToString()
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => s.StartsWith("at Dungaw.", StringComparison.Ordinal) && !s.Contains("LogRecorder"))
            .Take(4)
            .Select(s => s[3..].Split(" + 0x")[0].Split(" in ")[0])
            .ToList();
        return steps.Count == 0 ? "" : "\n      at " + string.Join("\n      at ", steps);
    }

    static string FirstLine(string text) => text.Split('\n', 2)[0].Trim();

    static async Task NoteMemoryAsync(CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                lock (Gate) NoteMemory();
                await Task.Delay(TimeSpan.FromSeconds(30), stop);
            }
        }
        catch (OperationCanceledException) { }
    }

    static void NoteMemory()
    {
        if (_file is null) return;
        using var self = Process.GetCurrentProcess();
        Put($"{Stamp()} memory: private {self.PrivateMemorySize64 / 1048576} MB, working set {self.WorkingSet64 / 1048576} MB, " +
            $".NET heap {GC.GetTotalMemory(false) / 1048576} MB, threads {self.Threads.Count}");
    }

    static string Stamp() => $"{DateTime.Now:HH:mm:ss.fff}";

    [ThreadStatic] static bool t_inPut;

    static void Put(string line)
    {
        if (_file is null) return;
        t_inPut = true;
        try
        {
            _file.WriteLine(line);
            _written += line.Length + 2;
        }
        catch (IOException) { }
        finally { t_inPut = false; }
    }
}
