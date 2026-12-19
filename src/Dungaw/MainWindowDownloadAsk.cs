using Microsoft.UI.Xaml;
using Dungaw.Tabs;
using Microsoft.Windows.Storage.Pickers;

namespace Dungaw;

/// Download using Dungaw (right-click a picture, a video or a link), and every
/// download while Settings asks where to save each: the card that asks first.
public sealed partial class MainWindow
{
    /// One question at a time: a second download waits for the first's answer.
    readonly SemaphoreSlim _asking = new(1, 1);

    void SetUpDownloadAsk()
    {
        _pages.DownloadRequested += ask => Run(DownloadUsingDungaw(ask));
        _pages.AskWhere = async ask => (await AskWhereToSave(ask))?.Path;
    }

    void SetUpDownloadAskCard(DownloadAskPanel card)
    {
        // Windows App SDK's picker: the older WinRT one doesn't open in an elevated app.
        card.PickFolder = async () => (await new FolderPicker(AppWindow.Id).PickSingleFolderAsync())?.Path;
        card.Inspect = (ask, cancel) => _pages.Downloads.InspectAsync(ask, cancel);
        card.FlyTarget = DownloadCardPoint;
    }

    async Task DownloadUsingDungaw(DownloadAsk ask)
    {
        var choice = await AskWhereToSave(ask);
        if (choice is null) return;
        if (await _pages.Downloads.StartAsync(ask, choice.Path) is null) ShowNotice("Dungaw can't download from that address.");
    }

    async Task<DownloadAskPanel.Choice?> AskWhereToSave(DownloadAsk ask)
    {
        await _asking.WaitAsync();
        try
        {
            CloseOverlays();
            var choice = await DownloadAskView.AskAsync(ask, _state.Settings.Downloads);
            if (choice is not null) Remember(choice);
            if (_tabs.Selected is { Url.Length: > 0 } tab) _pages.Focus(tab);
            return choice;
        }
        finally { _asking.Release(); }
    }

    /// The folder goes first among the recent ones, and is kept (or let go) as the
    /// place for files of its kind, as the checkbox said.
    void Remember(DownloadAskPanel.Choice choice)
    {
        var prefs = _state.Settings.Downloads;
        prefs.Used(choice.Folder);
        var key = choice.Kind.ToString();
        if (choice.Remember) prefs.Folders[key] = choice.Folder;
        else if (prefs.Folders.TryGetValue(key, out var kept) && string.Equals(kept, choice.Folder, StringComparison.OrdinalIgnoreCase))
            prefs.Folders.Remove(key);
        _state.SettingsChanged();
    }

    /// The foot of the sidebar, where the download's card shows, in the card's own
    /// coordinates; null when the sidebar is away (the card then just leaves).
    Windows.Foundation.Point? DownloadCardPoint()
    {
        if (Sidebar.Visibility != Visibility.Visible || Sidebar.ActualWidth < 120 || Sidebar.ActualHeight <= 0) return null;
        var foot = new Windows.Foundation.Point(Sidebar.ActualWidth / 2, Math.Max(0, Sidebar.ActualHeight - 44));
        return Sidebar.TransformToVisual(DownloadAskView).TransformPoint(foot);
    }
}
