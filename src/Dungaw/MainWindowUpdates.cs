using Microsoft.UI.Windowing;
using Dungaw.Look;
using Dungaw.Tabs;
using Dungaw.Updates;

namespace Dungaw;

/// What the window shows of updates: the banner at the top of the page, and the dot
/// on the settings button.
public sealed partial class MainWindow
{
    /// The banner was sent away: not again until Dungaw is next opened.
    bool _updateLater;

    void SetUpUpdates()
    {
        UpdateBanner.RestartRequested += RestartToUpdate;
        UpdateBanner.RetryRequested += () => _ = _updater.CheckAsync(evenIfRecent: true);
        UpdateBanner.LaterRequested += () => { _updateLater = true; ShowUpdateBanner(); };
        UpdateBanner.NotesRequested += () =>
        {
            if (!_space.IsLocked && _updater.FoundVersion is { } version)
                _tabs.Add(new Tab($"{Updater.ReleasesUrl}/releases/tag/v{version}"));
        };
        PageFrame.SizeChanged += (_, e) => UpdateBanner.Fit(e.NewSize.Width);
        // Out of the way of a video in full screen, and back after it.
        AppWindow.Changed += (_, e) => { if (e.DidPresenterChange) ShowUpdateBanner(); };
        _updater.Changed += () =>
        {
            bool ready = _updater.State == UpdateState.Ready;
            Motion.Toggle(UpdateDot, ready, e => Motion.Pop(e, 120, 0.2f));
            // With tabs across the top, the settings button is out of sight: on the ⋮ menu.
            Motion.Toggle(TopUpdateDot, ready && TopOn, e => Motion.Pop(e, 120, 0.2f));
            ShowUpdateBanner();
        };
        _updater.Start();
    }

    /// The banner as things are now: called whenever the updater, or what it waits for, changes.
    void ShowUpdateBanner()
    {
        bool busy = WelcomeUp || AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen;
        var notice = UpdateNotices.For(_updater.State, _updater.FoundVersion, _updateLater, busy);
        // Going, it keeps what it said.
        if (notice != UpdateNotice.None) UpdateBanner.Say(notice, _updater.FoundVersion!, _updater.Progress);
        Motion.Toggle(UpdateBanner, notice != UpdateNotice.None,
            e => Motion.FadeUp(e, 0, -18, 460), e => Motion.SlideOut(e, 0, -12, 200));
    }
}
