using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dungaw;

/// One version's notes, as written in src/Dungaw/ReleaseNotes.json.
public sealed class Release
{
    public string Version { get; set; } = "";
    /// When it was released, as "2026-12-04"; may be left out.
    public string? Date { get; set; }
    public List<string> Added { get; set; } = [];
    public List<string> Changed { get; set; } = [];
    public List<string> Optimized { get; set; } = [];

    [JsonIgnore]
    public bool IsEmpty => Added.Count == 0 && Changed.Count == 0 && Optimized.Count == 0;

    [JsonIgnore]
    public DateOnly? Day => DateOnly.TryParse(Date, out var d) ? d : null;
}

/// The notes behind the "What's new" card, shown once on the first launch after
/// an update: every version newer than the one last seen, up to the one running.
public static class ReleaseNotes
{
    /// The file's versions, newest first; anything unreadable is left out.
    public static IReadOnlyList<Release> Parse(string json)
    {
        List<Release>? all;
        try { all = JsonSerializer.Deserialize(json, ReleaseJson.Default.ListRelease); }
        catch (JsonException) { return []; }
        return (all ?? [])
            .Where(r => VersionOf(r.Version) is not null && !r.IsEmpty)
            .OrderByDescending(r => VersionOf(r.Version))
            .ToList();
    }

    /// What to show on this launch, newest first. Nothing on a first launch (the
    /// welcome is showing) or when nothing has changed since the last look. When
    /// no version was ever noted as seen (an update from before the card existed),
    /// just the running version's notes.
    public static IReadOnlyList<Release> ToShow(IReadOnlyList<Release> all, string? lastSeen, string current, bool firstRun)
    {
        if (firstRun || VersionOf(current) is not { } now) return [];
        var seen = VersionOf(lastSeen);
        if (seen is not null && seen >= now) return [];
        return all
            .Where(r => VersionOf(r.Version) is { } v && v <= now && (seen is null ? v == now : v > seen))
            .ToList();
    }

    /// Every version up to the running one, newest first (Settings › About).
    public static IReadOnlyList<Release> UpTo(IReadOnlyList<Release> all, string current) =>
        VersionOf(current) is { } now ? all.Where(r => VersionOf(r.Version) <= now).ToList() : all;

    /// "1.2.3" (or "1.2"), read as a version; null when it isn't one.
    public static Version? VersionOf(string? version) =>
        System.Version.TryParse(version?.Trim().TrimStart('v', 'V'), out var v)
            ? new Version(v.Major, v.Minor, Math.Max(v.Build, 0))
            : null;
}

/// The notes file as it's written by hand: comments and trailing commas allowed.
[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true,
    ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true)]
[JsonSerializable(typeof(List<Release>))]
internal partial class ReleaseJson : JsonSerializerContext;
