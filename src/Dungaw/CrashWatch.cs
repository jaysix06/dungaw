using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;

namespace Dungaw;

/// Crashes that end Dungaw before it can write anything (an error in the window's
/// native code does): the next launch finds Windows' record of them and puts it in
/// crash.log, with the last things Dungaw did. Those are kept as they happen in a file
/// that is memory shared with Windows, so they outlive the crash. They say what was
/// opened or shown, never which site.
static partial class CrashWatch
{
    const int Size = 4096, Kept = 16;
    /// How far back Windows' records are read.
    const long LookBackMs = 7L * 24 * 60 * 60 * 1000;

    static readonly Lock Gate = new();
    static readonly Queue<string> Steps = new();
    static MemoryMappedViewAccessor? _view;
    static int _lastPid;
    static List<string> _lastSteps = [];

    /// Once, by the copy that has the window: what the last run left, then this run's own.
    public static void Start()
    {
        try
        {
            var file = File.Open(AppInfo.PathFor("steps.bin"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
            var map = MemoryMappedFile.CreateFromFile(file, null, Size, MemoryMappedFileAccess.ReadWrite, HandleInheritability.None, leaveOpen: false);
            var view = map.CreateViewAccessor(0, Size);
            var bytes = new byte[Size];
            view.ReadArray(0, bytes, 0, Size);
            var lines = Encoding.UTF8.GetString(bytes).Split('\0')[0].Split('\n', StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length > 0 && int.TryParse(lines[0], out _lastPid)) _lastSteps = [.. lines[1..]];
            lock (Gate) _view = view;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        Step("started");
        // Not reached by a crash.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Step(CrashReport.Closed);
        _ = Task.Run(async () =>
        {
            // Windows can take a moment to write its record: looked for again later.
            foreach (var last in new[] { false, true })
            {
                await Task.Delay(TimeSpan.FromSeconds(last ? 30 : 2));
                try { Collect(last); }
                catch (Exception e) { App.WriteCrash(new InvalidOperationException("Windows' crash records couldn't be read.", e)); }
            }
        });
    }

    /// The last of them, for StallWatch.
    public static string LastStep { get; private set; } = "";

    /// Something Dungaw did. No addresses, titles or anything typed.
    public static void Step(string what)
    {
        LastStep = what;
        lock (Gate)
        {
            if (_view is null) return;
            if (Steps.Count == Kept) Steps.Dequeue();
            Steps.Enqueue($"{DateTime.Now:HH:mm:ss.fff} {what}");
            var bytes = new byte[Size];
            var text = $"{Environment.ProcessId}\n{string.Join('\n', Steps)}";
            Encoding.UTF8.GetBytes(text.AsSpan(0, Math.Min(text.Length, Size / 4)), bytes);
            _view.WriteArray(0, bytes, 0, Size);
        }
    }

    static void Collect(bool last)
    {
        if (Environment.ProcessPath is not { } app) return;
        var log = File.Exists(App.CrashLogPath) ? File.ReadAllText(App.CrashLogPath) : "";
        var records = Records();
        foreach (var report in CrashReport.Missing(records, app, log))
        {
            var dump = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CrashDumps", $"{Path.GetFileName(app)}.{report.ProcessId}.dmp");
            App.AppendCrashLog(report.Entry(Environment.OSVersion.VersionString,
                report.ProcessId == _lastPid ? _lastSteps : [], File.Exists(dump) ? dump : null));
        }
        if (last && !records.Any(r => r.ProcessId == _lastPid)
            && CrashReport.Unexplained(_lastSteps, DateTime.Now, AppInfo.Version, Environment.OSVersion.VersionString) is { } entry)
            App.AppendCrashLog(entry);
    }

    // ------------------------------------------------------------ Windows' Application log

    static List<CrashReport> Records()
    {
        var found = new List<CrashReport>();
        var name = Path.GetFileName(Environment.ProcessPath);
        // 0x201: a log by its name, newest first.
        nint query = EvtQuery(0, "Application",
            $"*[System[Provider[@Name='Application Error'] and EventID=1000 and TimeCreated[timediff(@SystemTime) <= {LookBackMs}]]]", 0x201);
        if (query == 0) throw new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError());
        try
        {
            var one = new nint[1];
            while (found.Count < 50 && EvtNext(query, 1, one, 2000, 0, out _))
            {
                try
                {
                    if (Xml(one[0]) is { } xml && xml.Contains(name!, StringComparison.OrdinalIgnoreCase)
                        && CrashReport.Parse(xml) is { } report) found.Add(report);
                }
                finally { EvtClose(one[0]); }
            }
        }
        finally { EvtClose(query); }
        return found;
    }

    static string? Xml(nint record)
    {
        // Asked its size first. 1: as XML. Sizes are in bytes.
        EvtRender(0, record, 1, 0, null, out int bytes, out _);
        if (bytes <= 0) return null;
        var text = new byte[bytes];
        return EvtRender(0, record, 1, bytes, text, out _, out _) ? Encoding.Unicode.GetString(text).Split('\0')[0] : null;
    }

    [LibraryImport("wevtapi.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint EvtQuery(nint session, string path, string query, int flags);

    [LibraryImport("wevtapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EvtNext(nint query, int size, [Out] nint[] events, int timeout, int flags, out int returned);

    [LibraryImport("wevtapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EvtRender(nint context, nint fragment, int flags, int size, [Out] byte[]? buffer, out int used, out int properties);

    [LibraryImport("wevtapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EvtClose(nint handle);

    // ------------------------------------------------------------ for checking a build

    /// With DUNGAW_DEBUG and DUNGAW_DEBUG_CRASH set: ends as such an error does.
    public static async void CrashForCheck()
    {
        await Task.Delay(4000);
        Step("crashing for a check");
        RaiseFailFastException(0, 0, 0);
    }

    [LibraryImport("kernel32.dll")]
    private static partial void RaiseFailFastException(nint record, nint context, int flags);
}
