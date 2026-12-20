namespace Dungaw.Store;

/// The files that couldn't be read at launch, and what Dungaw says about them.
public sealed class LoadReport
{
    readonly List<string> _restored = [], _lost = [];

    /// what: as the notice names it ("settings", "open tabs").
    public void Add(string what, LoadOutcome outcome)
    {
        if (outcome == LoadOutcome.FromCopy) _restored.Add(what);
        else if (outcome == LoadOutcome.Lost) _lost.Add(what);
    }

    /// One or two sentences, or null when everything was read.
    public string? Notice
    {
        get
        {
            var parts = new List<string>();
            if (_restored.Count > 0)
                parts.Add($"Your {Join(_restored)} couldn't be read, so Dungaw put back its last copy.");
            if (_lost.Count > 0)
                parts.Add($"Your {Join(_lost)} couldn't be read and had to start over. The damaged file is kept in Dungaw's data folder.");
            return parts.Count == 0 ? null : string.Join(" ", parts);
        }
    }

    static string Join(List<string> names) => names.Count switch
    {
        1 => names[0],
        _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
    };
}
