using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Dungaw.Store;

/// How reading one of the files went.
public enum LoadOutcome
{
    /// Read, or not there yet.
    Fine,
    /// It couldn't be read; what's in use is the copy kept beside it.
    FromCopy,
    /// Neither it nor its copy could be read: started afresh.
    Lost,
}

/// Small JSON files in the data folder, written whole and atomically: a crash
/// mid-write leaves the previous version, never half a file. Each has a copy
/// beside it (session.json.copy), the same but written after it, for when the
/// file itself can't be read: a power cut, a bad disk, another program.
public static class JsonStore
{
    /// The copy kept beside path. It holds nothing path doesn't, so what's taken
    /// out (a page from history) is gone from both.
    public static string CopyOf(string path) => path + ".copy";
    /// Where an unreadable file is kept, for a look at what went wrong.
    public static string BrokenOf(string path) => path + ".broken";

    public static T Load<T>(string path, JsonTypeInfo<T> type) where T : new() => Load(path, type, out _);

    /// Reads path as T (its type info from StoreJson, or the app's own context). A
    /// missing file gives a new T, copy or not: it's the first launch, or someone
    /// deleted it to start over. An unreadable one is set aside and its copy put in
    /// its place; a new T if that can't be read either.
    public static T Load<T>(string path, JsonTypeInfo<T> type, out LoadOutcome outcome) where T : new()
    {
        outcome = LoadOutcome.Fine;
        if (!File.Exists(path)) return new T();
        if (TryRead(path, type, out var value)) return value;

        // Set aside for inspection rather than overwritten: the next launch doesn't
        // find it, and say so, all over again.
        try { File.Move(path, BrokenOf(path), overwrite: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }

        if (!TryRead(CopyOf(path), type, out value))
        {
            outcome = LoadOutcome.Lost;
            return new T();
        }
        outcome = LoadOutcome.FromCopy;
        // Put right now: the next change to this file may be a long way off.
        try { Replace(path, File.ReadAllBytes(CopyOf(path)), wait: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return value;
    }

    static bool TryRead<T>(string path, JsonTypeInfo<T> type, out T value) where T : new()
    {
        value = new T();
        for (int tries = 1; ; tries++)
        {
            try
            {
                if (!File.Exists(path)) return false;
                using var stream = File.OpenRead(path);
                value = JsonSerializer.Deserialize(stream, type) ?? new T();
                return true;
            }
            catch (JsonException) { return false; }
            // Held for a moment by a virus scanner or a backup: it may well be fine.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (tries == 4) return false;
                Thread.Sleep(50);
            }
        }
    }

    /// value to path and its copy at once, without waiting for the disk: for a file saved
    /// on the window's own thread (the list of downloads, saved while they fill the disk).
    public static void Save<T>(string path, T value, JsonTypeInfo<T> type)
    {
        var bytes = Serialize(value, type);
        Replace(path, bytes, wait: false);
        Replace(CopyOf(path), bytes, wait: false);
    }

    /// value as the UTF-8 JSON Save would write, to write later (or on another thread) with WriteAtomic.
    public static byte[] Serialize<T>(T value, JsonTypeInfo<T> type) => JsonSerializer.SerializeToUtf8Bytes(value, type);

    /// Bytes to path, whole or not at all, then to its copy. One after the other,
    /// so one of the two is good whenever the power goes.
    public static void WriteAtomic(string path, byte[] bytes)
    {
        Replace(path, bytes, wait: true);
        Replace(CopyOf(path), bytes, wait: true);
    }

    static void Replace(string path, byte[] bytes, bool wait)
    {
        var temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(bytes);
            // On the disk, not only in Windows' memory, before it takes the old one's
            // place: a power cut could otherwise leave a file of the right size, all zeros.
            if (wait) stream.Flush(flushToDisk: true);
        }
        File.Move(temp, path, overwrite: true);
    }

    /// Any text file that can be had again (a filter list), whole or not at all; no
    /// copy, and not waited for to reach the disk.
    public static async Task WriteAtomicAsync(string path, string text, CancellationToken cancel = default)
    {
        var temp = path + ".tmp";
        await File.WriteAllTextAsync(temp, text, cancel).ConfigureAwait(false);
        File.Move(temp, path, overwrite: true);
    }
}
