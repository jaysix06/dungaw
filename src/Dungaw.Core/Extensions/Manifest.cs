using System.Text.Json;
using System.Text.Json.Nodes;

namespace Dungaw.Extensions;

/// An extension's manifest.json, read the lenient way Chrome reads it (comments
/// and trailing commas allowed) and written back indented.
static class Manifest
{
    static readonly JsonDocumentOptions Reading = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
    static readonly JsonSerializerOptions Writing = new() { WriteIndented = true };

    public static string PathIn(string folder) => Path.Combine(folder, "manifest.json");

    /// The folder's manifest, or null when there is none or it can't be read.
    public static JsonObject? Load(string folder)
    {
        var path = PathIn(folder);
        if (!File.Exists(path)) return null;
        try { return JsonNode.Parse(File.ReadAllText(path), documentOptions: Reading)?.AsObject(); }
        catch (JsonException) { return null; }
    }

    public static void Save(string folder, JsonObject manifest) =>
        File.WriteAllText(PathIn(folder), manifest.ToJsonString(Writing));
}
