using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Dungaw.Transfers;

/// A plain reason a download stopped, said to the person ("not enough space on D:").
public sealed class TransferProblem(string reason, bool fileChanged = false) : Exception(reason)
{
    public bool FileChanged { get; } = fileChanged;
}

/// "&lt;final&gt;.dungaw-part" beside the destination: the whole file's size from the
/// start, each piece written at its own offset. Renamed to the final name once
/// every byte is there.
public sealed class PartFile : IDisposable
{
    public const string Suffix = ".dungaw-part";
    /// Room kept free on the drive beyond the file itself.
    const long Headroom = 128L * 1024 * 1024;
    const long SparseFrom = 5L * 1024 * 1024;
    const long Fat32Largest = 4L * 1024 * 1024 * 1024 - 1;

    readonly SafeFileHandle _handle;
    public string Path { get; }
    public long Size { get; }

    PartFile(string path, long size, SafeFileHandle handle)
    {
        Path = path;
        Size = size;
        _handle = handle;
    }

    public static string PathFor(string finalPath) => finalPath + Suffix;
    public static string FinalPathOf(string partPath) =>
        partPath.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase) ? partPath[..^Suffix.Length] : partPath;

    /// Still there, at the size it was made with: worth resuming.
    public static bool IsIntact(string partPath, long size)
    {
        try { return new FileInfo(partPath) is { Exists: true } info && info.Length == size; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    /// A new part file for a download of this size (one left from before is replaced).
    public static PartFile Create(string partPath, long size)
    {
        CheckRoom(partPath, size, size);
        // Made sparse and sized through a plain handle (the control call wants one
        // that isn't overlapped), then opened again for writing from several connections.
        using (var plain = Open(partPath, FileMode.Create, FileOptions.None))
        {
            try
            {
                if (size >= SparseFrom) MakeSparse(plain);
                RandomAccess.SetLength(plain, size);
            }
            catch (IOException e) { throw Explain(e, partPath); }
        }
        return new PartFile(partPath, size, Open(partPath, FileMode.Open));
    }

    /// The part file a paused download left, to carry on writing.
    public static PartFile Reopen(string partPath, long size, long stillToWrite)
    {
        if (!IsIntact(partPath, size)) throw new TransferProblem("the unfinished file is gone");
        CheckRoom(partPath, size, stillToWrite);
        return new PartFile(partPath, size, Open(partPath, FileMode.Open));
    }

    static SafeFileHandle Open(string path, FileMode mode, FileOptions options = FileOptions.Asynchronous)
    {
        try
        {
            if (System.IO.Path.GetDirectoryName(path) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
            return File.OpenHandle(path, mode, FileAccess.ReadWrite, FileShare.Read, options);
        }
        catch (UnauthorizedAccessException) { throw new TransferProblem("Dungaw can't write to " + System.IO.Path.GetDirectoryName(path)); }
        catch (IOException e) { throw Explain(e, path); }
    }

    static void CheckRoom(string path, long size, long needed)
    {
        DriveInfo drive;
        try
        {
            if (System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(path)) is not { Length: > 0 } root) return;
            drive = new DriveInfo(root);
            if (!drive.IsReady) return;
            if (drive.DriveFormat.Equals("FAT32", StringComparison.OrdinalIgnoreCase) && size > Fat32Largest)
                throw new TransferProblem($"{DriveName(path)} can't hold files over 4 GB");
            if (drive.AvailableFreeSpace < needed + Headroom)
                throw new TransferProblem("not enough space on " + DriveName(path));
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { /* can't tell: try anyway */ }
    }

    static string DriveName(string path) =>
        (System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(path)) ?? path).TrimEnd('\\', '/');

    /// Disk full or not allowed, said plainly; anything else as what it is.
    public static TransferProblem Explain(Exception e, string path)
    {
        if (e is UnauthorizedAccessException) return new TransferProblem("Dungaw can't write to " + System.IO.Path.GetDirectoryName(path));
        int code = e.HResult & 0xFFFF;
        return code is 112 or 39 // ERROR_DISK_FULL, ERROR_HANDLE_DISK_FULL
            ? new TransferProblem("not enough space on " + DriveName(path))
            : new TransferProblem("Dungaw couldn't write the file");
    }

    public async ValueTask WriteAsync(long offset, ReadOnlyMemory<byte> bytes, CancellationToken cancel)
    {
        try { await RandomAccess.WriteAsync(_handle, bytes, offset, cancel).ConfigureAwait(false); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Explain(e, Path); }
    }

    public ValueTask<int> ReadAsync(long offset, Memory<byte> into, CancellationToken cancel) =>
        RandomAccess.ReadAsync(_handle, into, offset, cancel);

    /// Everything written so far is on the disk, not just in the cache: done
    /// before each save of the resume state, so the state never claims more.
    public void Flush()
    {
        try { RandomAccess.FlushToDisk(_handle); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Explain(e, Path); }
    }

    public void Dispose() => _handle.Dispose();

    public void Delete()
    {
        Dispose();
        try { File.Delete(Path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// Every byte is there: the part file takes the final name (another if that
    /// was taken meanwhile) and is marked as from the internet, so SmartScreen
    /// still checks it. Gives back the final path.
    public string Finish(string finalPath, string? hostUrl, string? referrerUrl)
    {
        try { Flush(); }
        finally { Dispose(); }
        var target = FileNames.Unique(finalPath);
        try
        {
            if (new FileInfo(Path).Length != Size) throw new TransferProblem("the downloaded file has the wrong size");
            Rename(Path, target);
        }
        // Refused as well as failed: a scanner may be holding the file, or the folder closed to Dungaw.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Explain(e, target); }
        MarkFromInternet(target, hostUrl, referrerUrl);
        return target;
    }

    /// Another program may be reading the file just as it's finished (a virus scanner
    /// does): given two seconds to let go of it.
    internal static void Rename(string from, string to)
    {
        for (int tries = 1; ; tries++)
        {
            try { File.Move(from, to); return; }
            catch (Exception e) when (tries < 10 && e is (IOException or UnauthorizedAccessException) && File.Exists(from) && !File.Exists(to))
            {
                Thread.Sleep(200);
            }
        }
    }

    /// The Mark of the Web: Zone.Identifier with the Internet zone, and where it
    /// came from unless that's to be kept private (null).
    public static void MarkFromInternet(string path, string? hostUrl, string? referrerUrl)
    {
        if (!OperatingSystem.IsWindows()) return;
        var text = "[ZoneTransfer]\r\nZoneId=3\r\n";
        if (referrerUrl is { Length: > 0 } && !referrerUrl.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            text += "ReferrerUrl=" + referrerUrl + "\r\n";
        if (hostUrl is { Length: > 0 }) text += "HostUrl=" + hostUrl + "\r\n";
        try { File.WriteAllText(path + ":Zone.Identifier", text); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException) { /* FAT32 has no streams */ }
    }

    // ------------------------------------------------------------ sparse

    const uint FsctlSetSparse = 0x000900C4;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool DeviceIoControl(SafeFileHandle device, uint code, IntPtr inBuffer, uint inSize,
        IntPtr outBuffer, uint outSize, out uint returned, IntPtr overlapped);

    /// On NTFS, the bytes not written yet take no room on the disk.
    static void MakeSparse(SafeFileHandle handle)
    {
        if (!OperatingSystem.IsWindows()) return;
        try { DeviceIoControl(handle, FsctlSetSparse, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero); }
        catch (Exception) { /* not sparse: it still works */ }
    }
}
