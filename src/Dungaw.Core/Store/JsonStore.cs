using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Dungaw.Store;

/// Small JSON files in the data folder, written whole and atomically: a crash
/// mid-write leaves the previous version, never half a file.
public static class JsonStore
{
    /// Reads path as T (its type info from StoreJson, or the app's own context);
    /// a missing or unreadable file gives a new T.
    public static T Load<T>(string path, JsonTypeInfo<T> type) where T : new()
    {
        try
        {
            if (!File.Exists(path)) return new T();
            using var stream = File.OpenRead(path);
            return JsonSerializer.Deserialize(stream, type) ?? new T();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // Keep the unreadable file for inspection rather than overwriting it.
            try { File.Copy(path, path + ".broken", overwrite: true); } catch (IOException) { }
            return new T();
        }
    }

    public static void Save<T>(string path, T value, JsonTypeInfo<T> type)
    {
        var temp = path + ".tmp";
        using (var stream = File.Create(temp))
            JsonSerializer.Serialize(stream, value, type);
        File.Move(temp, path, overwrite: true);
    }

    /// value as the UTF-8 JSON Save would write, to write later (or on another thread) with WriteAtomic.
    public static byte[] Serialize<T>(T value, JsonTypeInfo<T> type) => JsonSerializer.SerializeToUtf8Bytes(value, type);

    /// Bytes to path, whole or not at all.
    public static void WriteAtomic(string path, byte[] bytes)
    {
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, bytes);
        File.Move(temp, path, overwrite: true);
    }

    /// Any text file, written the same way: whole, or not at all.
    public static async Task WriteAtomicAsync(string path, string text, CancellationToken cancel = default)
    {
        var temp = path + ".tmp";
        await File.WriteAllTextAsync(temp, text, cancel).ConfigureAwait(false);
        File.Move(temp, path, overwrite: true);
    }
}
