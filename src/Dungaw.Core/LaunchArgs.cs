using System.Text;

namespace Dungaw;

/// What a launch of Dungaw asks for, from its command line: addresses to open
/// (from another app, a link, a file), and the taskbar's New tab and New private
/// tab (the jump list), as --new-tab and --new-private-tab. The same whether
/// Dungaw is starting or already open.
public sealed record LaunchArgs(IReadOnlyList<string> Addresses, bool NewTab, bool NewPrivateTab)
{
    public const string NewTabFlag = "--new-tab", NewPrivateTabFlag = "--new-private-tab";

    public static readonly LaunchArgs None = new([], false, false);

    public bool IsEmpty => Addresses.Count == 0 && !NewTab && !NewPrivateTab;

    public static LaunchArgs Parse(IEnumerable<string> words)
    {
        var list = words.ToList();
        bool Has(string flag) => list.Any(w => string.Equals(w.Trim().Trim('"'), flag, StringComparison.OrdinalIgnoreCase));
        return new(AddressesIn(list).ToList(), Has(NewTabFlag), Has(NewPrivateTabFlag));
    }

    public static LaunchArgs Parse(string commandLine) => Parse(SplitCommandLine(commandLine));

    /// The addresses among command-line words: "https://..." or things like
    /// "example.com", skipping the program's own path and any -switches.
    public static IEnumerable<string> AddressesIn(IEnumerable<string> words)
    {
        foreach (var raw in words)
        {
            var word = raw.Trim().Trim('"');
            if (word.Length == 0 || word.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
            if (word.StartsWith('-')) continue;
            if (File.Exists(word)) { yield return new Uri(Path.GetFullPath(word)).AbsoluteUri; continue; }
            if (Address.Omnibox.AsAddress(word) is { } url) yield return url;
        }
    }

    /// Splits a command line as Windows does, quotes included.
    public static List<string> SplitCommandLine(string commandLine)
    {
        var words = new List<string>();
        var current = new StringBuilder();
        bool quoted = false;
        foreach (var c in commandLine)
        {
            if (c == '"') { quoted = !quoted; continue; }
            if (char.IsWhiteSpace(c) && !quoted)
            {
                if (current.Length > 0) { words.Add(current.ToString()); current.Clear(); }
                continue;
            }
            current.Append(c);
        }
        if (current.Length > 0) words.Add(current.ToString());
        return words;
    }
}
