using System.Globalization;

namespace Dungaw;

/// How numbers and times read in the window, the same everywhere: "3 pages",
/// "2 hours ago", "Yesterday".
public static class Words
{
    /// A moment for a log, in the computer's own time and saying so: "2026-12-23 15:11:14 +08:00".
    public static string Stamp(DateTime at) =>
        new DateTimeOffset(at.ToLocalTime()).ToString("yyyy-MM-dd HH:mm:ss zzz", System.Globalization.CultureInfo.InvariantCulture);

    /// "1 page", "12 pages", "1,204 pages".
    public static string Count(int n, string one, string? many = null) =>
        n.ToString("N0", CultureInfo.CurrentCulture) + " " + (n == 1 ? one : many ?? one + "s");

    /// Roughly how long ago: "just now", "5 minutes ago", "1 hour ago", "3 days ago".
    public static string Ago(DateTime utc, DateTime nowUtc)
    {
        var span = nowUtc - utc;
        if (span.TotalMinutes < 2) return "just now";
        if (span.TotalHours < 1) return Count((int)span.TotalMinutes, "minute") + " ago";
        if (span.TotalDays < 1) return Count((int)span.TotalHours, "hour") + " ago";
        return Count((int)span.TotalDays, "day") + " ago";
    }

    /// When, as a list shows it: the time if today, "Yesterday", or the date
    /// (with the year only when it isn't this one).
    public static string When(DateTime utc, DateTime nowUtc)
    {
        var local = utc.ToLocalTime();
        var today = nowUtc.ToLocalTime().Date;
        if (local.Date == today) return local.ToString("t", CultureInfo.CurrentCulture);
        if (local.Date == today.AddDays(-1)) return "Yesterday";
        return local.ToString(local.Year == today.Year ? "d MMM" : "d MMM yyyy", CultureInfo.CurrentCulture);
    }

    /// A day's heading in a list grouped by day (both dates local): "Today",
    /// "Yesterday", the weekday within the week, else the date, with the year only
    /// when it isn't this one.
    public static string Day(DateTime day, DateTime today)
    {
        day = day.Date; today = today.Date;
        if (day == today) return "Today";
        if (day == today.AddDays(-1)) return "Yesterday";
        var culture = CultureInfo.CurrentCulture;
        if (day > today.AddDays(-7) && day < today) return day.ToString("dddd", culture);
        return day.ToString(day.Year == today.Year ? "dddd, d MMMM" : "d MMMM yyyy", culture);
    }
}
