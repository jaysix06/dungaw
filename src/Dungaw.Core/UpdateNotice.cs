namespace Dungaw.Updates;

public enum UpdateState { NotInstalled, UpToDate, Checking, Downloading, Ready, Failed }

/// What the update banner says.
public enum UpdateNotice
{
    /// No banner.
    None,
    /// A newer version was found and is on its way.
    Downloading,
    /// It's here: a restart puts it in place.
    Ready,
    /// It was found, but its download stopped.
    Failed,
}

/// When the update banner shows, and which one.
public static class UpdateNotices
{
    /// found: the newer version, once a check has found one. later: the banner was
    /// sent away since Dungaw opened. busy: something else has the window (the
    /// welcome, What's new, a video in full screen).
    ///
    /// A check that fails says nothing: offline, there is nothing to do about it.
    public static UpdateNotice For(UpdateState state, string? found, bool later, bool busy)
    {
        if (found is null || later || busy) return UpdateNotice.None;
        return state switch
        {
            UpdateState.Ready => UpdateNotice.Ready,
            UpdateState.Failed => UpdateNotice.Failed,
            // Checking with one already found is Try again, on its way to the download.
            UpdateState.Downloading or UpdateState.Checking => UpdateNotice.Downloading,
            _ => UpdateNotice.None,
        };
    }
}
