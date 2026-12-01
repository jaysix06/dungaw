using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Dungaw.Tabs;

namespace Dungaw;

/// More of Settings › Appearance, as Search has it: the column folded to a strip
/// of icons, its buttons at the top, letters instead of site icons, the address's
/// width with tabs across the top, and what another tab is playing.
public sealed partial class MainWindow
{
    const double IconsOnlyWidth = 60;

    /// The column is a narrow strip of icons (folded with Ctrl+S, Settings › Appearance).
    bool _iconsOnly;

    /// ApplyLook's part for these; true when the column is a strip of icons.
    bool ApplyTabsLook(bool top, bool folded)
    {
        var look = LookNow;

        _iconsOnly = folded && look.FoldToIcons && !top;
        if (_iconsOnly)
        {
            Sidebar.Visibility = Visibility.Visible;
            SidebarColumn.Width = new GridLength(IconsOnlyWidth);
        }
        // Even on both sides as a strip, so its 44 wide pinned tiles and tab icons
        // share one middle.
        Sidebar.Padding = _iconsOnly ? new Thickness(8, 0, 8, 8) : new Thickness(8, 0, 6, 8);
        var full = _iconsOnly ? Visibility.Collapsed : Visibility.Visible;
        NavButtons.Visibility = TopButtonsSlot.Visibility = SidebarFoot.Visibility = full;
        SideAddressSlot.Visibility = _iconsOnly || look.AddressAbovePage && !top ? Visibility.Collapsed : Visibility.Visible;
        // The space's name stays above its pinned tabs, in the middle of a strip.
        SpaceNameText.TextAlignment = _iconsOnly ? TextAlignment.Center : TextAlignment.Left;
        SpaceNameText.Margin = _iconsOnly ? new Thickness(0, 2, 0, 2) : new Thickness(6, 2, 6, 2);
        // A strip has no room beside the name for a new tab and the menu.
        SpaceButtons.Visibility = full;
        PinSeparator.Margin = _iconsOnly ? new Thickness(8, 2, 8, 8) : new Thickness(6, 2, 6, 8);
        UpdateSwipeNeighbours();

        // Settings: at the top, or at the foot.
        // (Parent isn't reliable before the window has loaded: both places are checked by name.)
        Panel slot = look.ButtonsAtTop ? TopButtonsSlot : FootRow, other = look.ButtonsAtTop ? FootRow : TopButtonsSlot;
        if (!slot.Children.Contains(FootButtons))
        {
            other.Children.Remove(FootButtons);
            slot.Children.Add(FootButtons);
        }

        TopAddressColumn.Width = new GridLength(Math.Clamp(look.AddressWidth, 200, 800));

        if (Tab.PreferLetters != look.Letters)
        {
            Tab.PreferLetters = look.Letters;
            foreach (var tab in _spaces.SelectMany(s => s.All).Concat(_tabs.All).Distinct()) tab.RefreshGlyph();
        }
        return _iconsOnly;
    }

    // ------------------------------------------------------------ what's playing

    /// The tab whose sound the card at the column's foot is about, and whether it's paused.
    Tab? _nowPlaying;
    bool _nowPlayingPaused;

    void SetUpNowPlaying()
    {
        _pages.AudioChanged += (tab, playing) => DispatcherQueue.TryEnqueue(() =>
        {
            if (playing) { _nowPlaying = tab; _nowPlayingPaused = false; }
            else if (tab == _nowPlaying) _nowPlayingPaused = true; // stopped: play it again from the card
            ShowNowPlaying();
        });
        _tabs.Closed += _ => ShowNowPlaying();
    }

    /// The card shows while another tab in this space plays (or was paused from it).
    /// Going to that tab puts the card away until you leave it again; a tab that
    /// closes, or is paused while you're on it, is forgotten.
    void ShowNowPlaying()
    {
        if (_nowPlaying is { } gone && !_tabs.All.Contains(gone) && !_spaces.Any(s => s.All.Contains(gone)))
            _nowPlaying = null;
        var front = _tabs.Selected;
        bool onIt = _nowPlaying is { } p && (p == front || p == front?.Partner);
        if (onIt && _nowPlayingPaused) _nowPlaying = null;
        bool show = LookNow.NowPlaying && _nowPlaying is { } t && !onIt && _tabs.All.Contains(t);
        Toggle(NowPlaying, show, e => Look.Motion.FadeUp(e, 0, 8, 300));
        if (!show) return;
        var playing = _nowPlaying!;
        NowPlayingText.Text = playing.DisplayTitle;
        NowPlayingIcon.Source = playing.Icon;
        NowPlayingNote.Visibility = playing.Icon is null ? Visibility.Visible : Visibility.Collapsed;
        NowPlayingToggle.Content = _nowPlayingPaused ? "" : ""; // play : pause
        ToolTipService.SetToolTip(NowPlayingToggle, _nowPlayingPaused ? "Play" : "Pause");
    }

    async void OnNowPlayingToggleClick(object sender, RoutedEventArgs e)
    {
        if (_nowPlaying is not { } tab) return;
        var now = await _pages.TogglePlayAsync(tab);
        if (now is { } playing) _nowPlayingPaused = !playing;
        ShowNowPlaying();
    }

    void OnNowPlayingGoClick(object sender, RoutedEventArgs e)
    {
        if (_nowPlaying is { } tab) _tabs.Select(tab);
    }
}
