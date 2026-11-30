using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Dungaw.Extensions;

/// What Dungaw needs from an extension's manifest.json.
public sealed record ManifestInfo(string Name, string Version, string? PopupPath, string? IconPath);

/// Unpacks a verified extension archive into its folder, with the manifest's
/// "key" set so the extension keeps its Chrome Web Store id.
public static class Unpacker
{
    public static void Unpack(byte[] archive, byte[] publicKey, string folder)
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(folder);
        var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        using (var zip = new ZipArchive(new MemoryStream(archive)))
            foreach (var entry in zip.Entries)
            {
                var target = Path.GetFullPath(Path.Combine(folder, entry.FullName));
                // No "../" escapes out of the extension's folder.
                if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                if (entry.FullName.EndsWith('/')) { Directory.CreateDirectory(target); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target, overwrite: true);
            }
        var manifestPath = Path.Combine(folder, "manifest.json");
        if (!File.Exists(manifestPath)) throw new CrxException("The package has no manifest.json.");
        var manifest = JsonNode.Parse(File.ReadAllText(manifestPath),
            documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })!.AsObject();
        manifest["key"] = Convert.ToBase64String(publicKey);
        File.WriteAllText(manifestPath, manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        Compat.Apply(folder);
    }

    /// Name, version, popup page and a toolbar-sized icon, read from the folder.
    /// "__MSG_name__" names are looked up in _locales (English, then the default).
    public static ManifestInfo? Read(string folder)
    {
        var path = Path.Combine(folder, "manifest.json");
        if (!File.Exists(path)) return null;
        JsonObject m;
        try
        {
            m = JsonNode.Parse(File.ReadAllText(path),
                documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })!.AsObject();
        }
        catch (JsonException) { return null; }
        string name = Localize(folder, m, m["name"]?.GetValue<string>() ?? Path.GetFileName(folder));
        // version_name first: the extension's own, where Dungaw marked the version (Compat).
        string version = m["version_name"]?.GetValue<string>() ?? m["version"]?.GetValue<string>() ?? "";
        var action = m["action"] ?? m["browser_action"] ?? m["page_action"];
        string? popup = action?["default_popup"]?.GetValue<string>();
        string? icon = BestIcon(action?["default_icon"]) ?? BestIcon(m["icons"]);
        return new ManifestInfo(name, version, popup, icon is null ? null : Path.Combine(folder, icon.TrimStart('/')));
    }

    static string? BestIcon(JsonNode? icons)
    {
        if (icons is JsonValue v) return v.GetValue<string>();
        if (icons is not JsonObject o || o.Count == 0) return null;
        // The size nearest 32 px (the toolbar button), larger rather than smaller.
        return o.Select(kv => (Size: int.TryParse(kv.Key, out var s) ? s : 0, Path: kv.Value?.GetValue<string>()))
                .Where(x => x.Path is not null)
                .OrderBy(x => x.Size >= 32 ? x.Size - 32 : 1000 + 32 - x.Size)
                .Select(x => x.Path).FirstOrDefault();
    }

    static string Localize(string folder, JsonObject manifest, string text)
    {
        if (!text.StartsWith("__MSG_", StringComparison.Ordinal) || !text.EndsWith("__", StringComparison.Ordinal)) return text;
        var key = text[6..^2];
        var locales = new[] { "en", "en_US", manifest["default_locale"]?.GetValue<string>() }.OfType<string>();
        foreach (var locale in locales)
        {
            var file = Path.Combine(folder, "_locales", locale, "messages.json");
            if (!File.Exists(file)) continue;
            try
            {
                var messages = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
                foreach (var (k, v) in messages)
                    if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase) && v?["message"]?.GetValue<string>() is { } msg)
                        return msg;
            }
            catch (JsonException) { }
        }
        return key;
    }
}
