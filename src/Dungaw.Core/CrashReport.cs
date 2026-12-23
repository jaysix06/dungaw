using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Dungaw;

/// Windows' own record of a program that closed on an error ("Application Error" in
/// its Application log). Errors in the window's native code end Dungaw on the spot,
/// with no chance to write anything down: this is what is left of them.
public sealed record CrashReport(
    DateTime AtUtc, string Version, string Module, string Code, string Offset, int ProcessId, string AppPath, string Id)
{
    /// From the event's XML; null when it isn't one, or lacks what makes it of use.
    public static CrashReport? Parse(string xml)
    {
        try
        {
            var root = XElement.Parse(xml);
            XNamespace ns = root.Name.Namespace;
            var at = root.Element(ns + "System")?.Element(ns + "TimeCreated")?.Attribute("SystemTime")?.Value;
            // By place, not name: older Windows leaves the names out.
            var data = root.Element(ns + "EventData")?.Elements(ns + "Data").Select(d => d.Value.Trim()).ToList();
            if (at is null || data is not { Count: >= 13 } || data[12].Length == 0) return null;
            var pid = data[8].StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? data[8][2..] : data[8];
            return new CrashReport(
                DateTime.Parse(at, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal),
                data[1], data[3], data[6].ToLowerInvariant(), data[7].TrimStart('0'),
                int.Parse(pid, NumberStyles.HexNumber, CultureInfo.InvariantCulture), data[10], data[12]);
        }
        catch (Exception e) when (e is XmlException or FormatException or OverflowException) { return null; }
    }

    /// What the code means, for the ones that come up.
    public string Meaning => Code switch
    {
        "c000027b" => "the window's own code (WinUI) met an error it can't go on from",
        "c0000005" => "it used memory that wasn't its own",
        "c00000fd" => "it ran out of stack",
        "c0000409" or "c0000602" => "it stopped itself on an error it can't go on from",
        "e0434352" => "an error in Dungaw's own code that nothing caught",
        _ => "an error nothing caught",
    };

    /// The entry for crash.log. Steps: the last things Dungaw did, oldest first.
    public string Entry(string windows, IReadOnlyList<string> steps, string? dump)
    {
        var text = $"{Words.Stamp(AtUtc)}  Dungaw {Version}  {windows}  (Dungaw closed, from Windows' record)\n" +
                   $"0x{Code} in {Module} + 0x{Offset}: {Meaning}\n";
        if (steps.Count > 0) text += "Just before:\n" + string.Concat(steps.Select(s => $"   {s}\n"));
        if (dump is not null) text += $"Memory dump: {dump}\n";
        return text + $"Report {Id}\n\n";
    }

    /// The last thing a run notes when it closes as it should.
    public const string Closed = "closed";

    /// The entry for a run that ended without closing and without a record from
    /// Windows; null when it closed, or left nothing.
    public static string? Unexplained(IReadOnlyList<string> steps, DateTime now, string version, string windows) =>
        steps.Count == 0 || steps[^1].EndsWith(" " + Closed, StringComparison.Ordinal) ? null
            : $"{Words.Stamp(now)}  Dungaw {version}  {windows}  (found on this launch)\n" +
              "The last run ended without closing, and Windows has no record of why: a crash, or it was ended by Task Manager or a shutdown.\n" +
              "Just before:\n" + string.Concat(steps.Select(s => $"   {s}\n")) + "\n";

    /// The ones for this program that the log doesn't have yet, oldest first.
    public static List<CrashReport> Missing(IEnumerable<CrashReport> found, string appPath, string log) =>
        [.. found.Where(r => r.AppPath.Equals(appPath, StringComparison.OrdinalIgnoreCase)
                             && !log.Contains(r.Id, StringComparison.OrdinalIgnoreCase))
                 .DistinctBy(r => r.Id).OrderBy(r => r.AtUtc)];
}
