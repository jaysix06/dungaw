using System.Text.Json;

namespace Dungaw.Address;

/// A search engine's suggestions for what's being typed, as OpenSearch's JSON has
/// them: ["typed", ["suggestion", "suggestion", ...], ...]. Anything else is none.
public static class EngineSuggestions
{
    /// Up to limit suggestions, without repeats or the typed text itself.
    public static IReadOnlyList<string> Parse(string json, string typed, int limit = 4)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() < 2) return [];
            var list = root[1];
            if (list.ValueKind != JsonValueKind.Array) return [];
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { typed.Trim() };
            var found = new List<string>(limit);
            foreach (var item in list.EnumerateArray())
            {
                if (found.Count >= limit) break;
                if (item.ValueKind != JsonValueKind.String) continue;
                var text = item.GetString()?.Trim();
                if (string.IsNullOrEmpty(text) || text.Length > 200 || !seen.Add(text)) continue;
                found.Add(text);
            }
            return found;
        }
        catch (JsonException) { return []; }
    }
}
