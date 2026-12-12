using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Dungaw.Tabs;

namespace Dungaw;

/// A tab's right-click menu, made as it opens so it only offers what fits that
/// tab: sound, split view (with plain names for which tab goes where), the rest.
public sealed partial class MainWindow
{
    void OnTabMenuOpening(object? sender, object e)
    {
        if (sender is not MenuFlyout menu) return;
        Look.GlassLook.Dress(menu);
        menu.Items.Clear();
        if ((menu.Target as FrameworkElement)?.DataContext is not Tab tab) return;

        MenuFlyoutItem Item(string text, string glyph, Action click, string? command = null)
        {
            var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
            if (command is not null && KeyHints.Of(command) is { Length: > 0 } key) item.KeyboardAcceleratorTextOverride = key;
            item.Click += (_, _) => click();
            menu.Items.Add(item);
            return item;
        }
        void Line() { if (menu.Items.Count > 0 && menu.Items[^1] is not MenuFlyoutSeparator) menu.Items.Add(new MenuFlyoutSeparator()); }

        if (tab.IsPinned) Item("Unpin", "", () => { _tabs.SetPinned(tab, false); SyncSelection(); });
        else Item("Pin", "", () => _tabs.SetPinned(tab, true));

        // Sound: this tab alone, or every tab of its site.
        Line();
        Item(tab.IsMuted ? "Unmute tab" : "Mute tab", tab.IsMuted ? "" : "",
            () => ToggleMute(tab), "mutetab");
        var site = Store.Sites.Key(Domains.HostOf(tab.Url));
        if (site.Length > 0)
        {
            bool siteMuted = _pages.IsSiteMuted(tab);
            Item(siteMuted ? $"Unmute {site}" : $"Mute {site}", siteMuted ? "" : "",
                () => _pages.SetSiteMuted(tab, !siteMuted));
        }
        if (menu.Target is FrameworkElement anchor)
        {
            // Opens its own flyout beside the tab (a menu can't hold a slider).
            var volume = Item(tab.Sound.IsPlain ? "Control volume" : $"Control volume ({tab.Sound.Tip})", "",
                () => ShowSoundFlyout(tab, anchor));
            // The same chevron a submenu draws (its glyph, icon font and size), not a small "›" in caption text.
            volume.KeyboardAcceleratorTextOverride = "";
            volume.Loaded += (_, _) =>
            {
                if (Look.VisualTree.FindChild<TextBlock>(volume, t => t.Name == "KeyboardAcceleratorTextBlock") is { } chevron)
                {
                    chevron.FontFamily = (Microsoft.UI.Xaml.Media.FontFamily)Application.Current.Resources["SymbolThemeFontFamily"];
                    chevron.FontSize = 12;
                    chevron.VerticalAlignment = VerticalAlignment.Center;
                }
            };
        }

        // Split view (a pinned tab stays pinned as half of one).
        {
            Line();
            if (tab.Partner is { } partner)
            {
                Item("Swap sides", "", () => SwapSplit(tab), "swapsplit");
                Item("Close split view", "", () => Unsplit(tab), "unsplit");
                Item("Close this side", "", () => CloseTab(tab));
            }
            else
            {
                if (_tabs.Selected is { Partner: { } other } inSplit && inSplit != tab)
                {
                    // The tab in front is already half of a split: this one takes the other half's place.
                    bool otherLeft = other.IsSplitLeft;
                    var swapIn = Item($"Replace \"{Short(other.DisplayTitle)}\" in split view", "",
                        () => SplitPair(otherLeft ? tab : inSplit, otherLeft ? inSplit : tab, front: inSplit));
                    ToolTipService.SetToolTip(swapIn, $"This tab goes where \"{Short(other.DisplayTitle)}\" is; that tab stays open");
                }
                else if (_tabs.Selected is { } current && current != tab)
                {
                    var with = Item("Split view with current tab", "", () => SplitPair(current, tab, front: current));
                    ToolTipService.SetToolTip(with, $"\"{Short(current.DisplayTitle)}\" on the left, this tab on the right");
                }
                menu.Items.Add(SplitWithMenu(tab));
            }
        }

        // Another space: "Move to space ›", one item each.
        if (_spaces.Count > 1)
        {
            Line();
            var move = new MenuFlyoutSubItem { Text = "Move to space", Icon = new FontIcon { Glyph = "" } };
            foreach (var space in _spaces.Where(s => s != _space))
            {
                var item = new MenuFlyoutItem
                {
                    Text = space.Tip,
                    Icon = new FontIcon { Glyph = space.Icon, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Look.Palette.Parse(space.Accent)) },
                };
                item.Click += (_, _) => MoveTabToSpace(tab, space);
                move.Items.Add(item);
            }
            menu.Items.Add(move);
        }

        Line();
        Item("Duplicate", "", () => Duplicate(tab), "duplicate");
        Item("Copy address", "", () => CopyAddress(tab), "copyurl");
        Line();
        Item("Close", "", () => { if (tab.IsPinned) _tabs.Close(tab); else CloseWithMotion(tab); }, "close");
    }

    /// "Split view with ›": this tab on the left, the chosen one (or a new tab) on the right.
    MenuFlyoutSubItem SplitWithMenu(Tab tab)
    {
        var sub = new MenuFlyoutSubItem { Text = "Split view with", Icon = new FontIcon { Glyph = "" } };
        var fresh = new MenuFlyoutItem { Text = "A new tab", Icon = new FontIcon { Glyph = "" } };
        fresh.Click += (_, _) => SplitWithNewTab(tab);
        sub.Items.Add(fresh);
        var others = _tabs.All.Where(t => t != tab && !t.IsSplit).ToList();
        if (others.Count > 0) sub.Items.Add(new MenuFlyoutSeparator());
        foreach (var other in others.Take(20))
        {
            var item = new MenuFlyoutItem { Text = Short(other.DisplayTitle) };
            if (other.Icon is { } icon) item.Icon = new ImageIcon { Source = icon };
            else item.Icon = new FontIcon { Glyph = "" };
            item.Click += (_, _) => SplitPair(tab, other, front: tab);
            sub.Items.Add(item);
        }
        return sub;
    }

    static string Short(string text) => text.Length > 40 ? text[..39] + "…" : text;

    // ------------------------------------------------------------ sound

    void OnSpeakerClick(object sender, RoutedEventArgs e)
    {
        if (TabOf(sender) is not { } tab) return;
        // Quiet because its whole site is muted: the speaker unmutes the site.
        if (tab.IsSiteMuted && !tab.IsMuted) _pages.SetSiteMuted(tab, false);
        else ToggleMute(tab);
    }

    void ToggleMute(Tab tab)
    {
        _pages.SetMuted(tab, !tab.IsMuted);
        ShowNotice(tab.IsMuted ? "Tab muted." : "Tab unmuted.");
    }
}
