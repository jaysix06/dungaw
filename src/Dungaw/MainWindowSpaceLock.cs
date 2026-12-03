using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Dungaw.Look;
using Dungaw.Store;
using Dungaw.Tabs;
using Windows.UI;

namespace Dungaw;

/// A locked space: its tabs aren't loaded into the column and its pages aren't
/// made until its PIN or password is given, over the page. It opens for as long
/// as Dungaw runs, or until Lock now; it is locked again at every launch.
public sealed partial class MainWindow
{
    /// Addresses from another app that came while every space was locked: they
    /// open once one is unlocked.
    readonly List<string> _pendingUrls = [];
    int _lockFails;
    DateTime _lockWaitUntil;
    bool _unlocking, _lockWaiting;
    const int TriesBeforeWait = 5, WaitSeconds = 30;

    /// The space in front's tabs into the column (made private in a private
    /// space), or, while it's locked, nothing and the lock over the page.
    void ShowSpaceTabs(bool fillEmpty = true)
    {
        _tabs.ProfileName = _space.Profile;
        _tabs.PrivateSpace = _space.Private;
        if (_space.IsLocked)
        {
            _tabs.Load([], [], null);
            ShowLock();
            return;
        }
        HideLock();
        _tabs.Load(_space.Pinned, _space.Normal, _space.Selected);
        if (fillEmpty && _tabs.Count == 0) NewTab();
    }

    /// Shortcuts that still work in front of a locked space: going to another
    /// space, making one, and the window's own.
    static bool WorksWhileLocked(string id) =>
        id is "nextspace" or "previousspace" or "newspace" or "settings" or "layout" or "fold"
        || id.StartsWith("space", StringComparison.Ordinal);

    void ShowLock()
    {
        var space = _space;
        var c = Palette.Parse(space.Accent);
        LockSpaceIcon.Glyph = space.Icon;
        LockSpaceIcon.Foreground = new SolidColorBrush(c);
        LockTile.Background = new SolidColorBrush(Color.FromArgb(0x24, c.R, c.G, c.B));
        LockGlow.Fill = new RadialGradientBrush
        {
            GradientStops =
            {
                new GradientStop { Color = Color.FromArgb(0x38, c.R, c.G, c.B), Offset = 0 },
                new GradientStop { Color = Color.FromArgb(0x00, c.R, c.G, c.B), Offset = 1 },
            },
        };
        LockSpaceName.Text = space.Name;
        bool pin = space.Lock!.IsPin;
        LockHint.Text = pin ? "Enter its PIN to see its tabs" : "Enter its password to see its tabs";
        LockBox.Password = "";
        LockBox.MaxLength = pin ? SpaceLock.LongestPin : 0;
        LockBox.InputScope = Scope(pin ? InputScopeNameValue.NumericPin : InputScopeNameValue.Password);
        LockBox.PlaceholderText = pin ? "" : "Password";
        // A PIN types into the field unseen: the dots stand in for it.
        LockBox.Opacity = pin ? 0 : 1;
        PinDots.Visibility = pin ? Visibility.Visible : Visibility.Collapsed;
        LockError.Text = "";
        _dotsShown = -1;
        DrawPinDots(0);
        SetLockedChrome(true);

        if (!Motion.IsShown(LockOverlay)) _ = Motion.Open(LockOverlay, e => Motion.FadeIn(e, 260));
        _ = Motion.Pop(LockBadgeTile, 80, 0.7f);
        Motion.Stagger([LockSpaceName, LockHint, LockEntry, LockError, UnlockButton], 140, 40, 10, 400);
        _ = Motion.FadeIn(LockGlow, 900, 60);
        Motion.Breathe(LockGlow, 1.08f, 7);
        DispatcherQueue.TryEnqueue(() => LockBox.Focus(FocusState.Programmatic));
        WaitOutTries();
    }

    void HideLock()
    {
        SetLockedChrome(false);
        _ = Motion.Close(LockOverlay, e => Motion.Leave(e, 280));
    }

    /// While a locked space is in front: nothing that would open a page in it.
    void SetLockedChrome(bool locked)
    {
        AddressBox.IsEnabled = !locked;
        SpaceButtons.IsHitTestVisible = !locked;
        Motion.FadeTo(SpaceButtons, locked ? 0 : 1, 220);
        // Extensions don't run in private tabs either.
        bool extensions = !locked && !_space.Private;
        PinnedExtensionsPanel.IsHitTestVisible = extensions;
        Motion.FadeTo(PinnedExtensionsPanel, extensions ? 1 : 0.35f, 220);
    }

    int _dotsShown = -1;

    /// A ring for each digit a PIN needs at least, filled as each is typed; more
    /// come as a longer one is typed.
    void DrawPinDots(int typed)
    {
        int slots = Math.Max(SpaceLock.ShortestPin, typed);
        while (PinDots.Children.Count < slots) PinDots.Children.Add(new Ellipse { Width = 11, Height = 11, StrokeThickness = 1.5 });
        while (PinDots.Children.Count > slots) PinDots.Children.RemoveAt(PinDots.Children.Count - 1);
        var ink = Palette.Brush("TextBrush");
        var muted = Palette.Brush("MutedTextBrush");
        for (int i = 0; i < slots; i++)
        {
            var dot = (Ellipse)PinDots.Children[i];
            dot.Fill = i < typed ? ink : null;
            dot.Stroke = i < typed ? ink : muted;
        }
        if (typed > _dotsShown && typed > 0 && _dotsShown >= 0) _ = Motion.Pop(PinDots.Children[typed - 1], 0, 0.4f);
        _dotsShown = typed;
    }

    void OnLockBoxChanged(object sender, RoutedEventArgs e)
    {
        if (_space.Lock is not { IsPin: true })
        {
            ClearLockError();
            return;
        }
        var digits = new string(LockBox.Password.Where(char.IsAsciiDigit).ToArray());
        if (digits != LockBox.Password) { LockBox.Password = digits; return; }
        if (digits.Length > 0) ClearLockError();
        DrawPinDots(digits.Length);
    }

    void OnLockBoxKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter) return;
        e.Handled = true;
        TryUnlock();
    }

    void OnUnlockClick(object sender, RoutedEventArgs e) => TryUnlock();

    void OnLockOverlayTapped(object sender, TappedRoutedEventArgs e)
    {
        if (LockBox.IsEnabled) LockBox.Focus(FocusState.Pointer);
    }

    async void TryUnlock()
    {
        var space = _space;
        if (!space.IsLocked || _unlocking || space.Lock is not { } lk || DateTime.UtcNow < _lockWaitUntil) return;
        var typed = LockBox.Password;
        if (typed.Length == 0) { Motion.Shake(LockEntry); return; }
        _unlocking = true;
        UnlockButton.IsEnabled = false;
        bool right = await Task.Run(() => lk.Matches(typed));
        _unlocking = false;
        UnlockButton.IsEnabled = true;
        if (space != _space || !space.IsLocked) return;
        if (!right)
        {
            LockBox.Password = "";
            Motion.Shake(LockEntry);
            if (++_lockFails >= TriesBeforeWait)
            {
                _lockFails = 0;
                _lockWaitUntil = DateTime.UtcNow.AddSeconds(WaitSeconds);
                WaitOutTries();
            }
            else ShowLockError(lk.IsPin ? "That isn't its PIN" : "That isn't its password");
            LockBox.Focus(FocusState.Programmatic);
            return;
        }
        _lockFails = 0;
        LockBox.Password = "";
        space.Unlocked = true;
        ShowSpaceTabs();
        UpdateSpaceName();
        _ = Motion.FadeUp(SpacePage, 60, 10, 380);
        if (_pendingUrls.Count > 0)
        {
            foreach (var url in _pendingUrls) _tabs.Add(new Tab(url));
            _pendingUrls.Clear();
        }
    }

    /// After too many wrong tries, a wait, counted down.
    async void WaitOutTries()
    {
        if (_lockWaiting) return;
        _lockWaiting = true;
        try
        {
            while (DateTime.UtcNow < _lockWaitUntil && Motion.IsShown(LockOverlay))
            {
                LockBox.IsEnabled = UnlockButton.IsEnabled = false;
                int left = (int)Math.Ceiling((_lockWaitUntil - DateTime.UtcNow).TotalSeconds);
                ShowLockError($"Too many tries. Try again in {left} s");
                await Task.Delay(1000);
            }
            if (!LockBox.IsEnabled)
            {
                LockBox.IsEnabled = UnlockButton.IsEnabled = true;
                ClearLockError();
                if (Motion.IsShown(LockOverlay)) LockBox.Focus(FocusState.Programmatic);
            }
        }
        finally { _lockWaiting = false; }
    }

    void ShowLockError(string text)
    {
        bool fresh = LockError.Text.Length == 0;
        LockError.Text = text;
        if (fresh) _ = Motion.FadeIn(LockError, 180);
    }

    void ClearLockError()
    {
        if (LockError.Text.Length == 0 || DateTime.UtcNow < _lockWaitUntil) return;
        LockError.Text = "";
    }

    /// Lock now: its tabs leave the column and their pages are let go (nothing
    /// keeps playing), until its PIN or password is given again.
    void LockSpace(Space space)
    {
        if (space.Lock is null || space.IsLocked) return;
        CloseOverlays();
        if (space == _space) (space.Pinned, space.Normal, space.Selected) = _tabs.Snapshot();
        space.Unlocked = false;
        if (space == _space)
        {
            HideGoToTab();
            ShowSpaceTabs();
            UpdatePinSeparator();
        }
        foreach (var tab in space.All) _pages.LetGo(tab);
        _state.SessionChanged();
    }
}
