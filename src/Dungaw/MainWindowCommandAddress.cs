using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using Dungaw.Look;
using Windows.Foundation;

namespace Dungaw;

/// Ctrl+L on a page: the one field leaves its place and flies to the page's middle,
/// growing wider and taller on the way, over the page dimmed, as a command panel.
/// Enter, Esc or a click outside flies it home again. There is only ever the one
/// field: its place keeps its room while it's away, empty. Clicking the field
/// where it lives still edits it there.
public sealed partial class MainWindow
{
    /// How long the field takes to fly between its place and the middle.
    const int FlightMs = 380;

    /// The field is in the panel (or on its way out of it).
    bool _commandOpen;
    bool _commandClosing;
    /// Counts the panel's comings and goings, so a close that finishes late doesn't
    /// send home a field opened again meanwhile.
    int _commandTurn;

    /// Where the field lives, its room kept while it's in the panel, and its text size there.
    Border? _heldAddressHome;
    double _homeFontSize = 14;

    /// The field's size and text size changing on the way (layout values, on the UI
    /// thread); where it is moves on the composition thread alongside.
    Storyboard? _flight;
    /// About to fly: laid out where it lands, but not there yet.
    bool _takingOff;

    void OpenCommandAddress()
    {
        // A blank tab's field is in the page's middle already; one being typed in stays put.
        if (_tabs.Selected is not { Url.Length: > 0, IsSplit: false } || AddressHasKeyboard && !_commandOpen)
        {
            FocusAddress();
            return;
        }
        if (_commandOpen && !_commandClosing)
        {
            FocusAddress();
            return;
        }
        // Where it starts from: its place now, if it's in sight there (not in a folded side).
        Rect? from = null;
        if (!_commandClosing && AddressField.ActualWidth > 0 && AddressField.Parent is Border home && home != CommandAddressSlot)
            from = BoundsInWindow(AddressField);
        _homeFontSize = _commandClosing ? _homeFontSize : AddressBox.FontSize;
        ClosePeek(refocus: false);
        _commandTurn++;
        _commandClosing = false;
        _commandOpen = true;
        StopFlight();
        _ = Motion.Open(CommandOverlay, _ => Motion.FadeIn(CommandScrim, 240));
        _takingOff = from is not null && Motion.On;
        FocusAddress(); // moves it into the panel, big
        CommandOverlay.UpdateLayout();
        _takingOff = false;
        if (from is { } start && Motion.On)
        {
            var end = BoundsInWindow(AddressField);
            _ = Fly(start, end, _homeFontSize, AddressBox.FontSize, outward: true);
        }
        else _ = Motion.SettleIn(CommandAddressHome, 0.96f, 300);
    }

    /// The field flies home as the page brightens again, then goes back into its place.
    void CloseCommandAddress()
    {
        if (!_commandOpen || _commandClosing) return;
        _commandClosing = true;
        int turn = ++_commandTurn;
        _ = Motion.Close(CommandOverlay, async overlay =>
        {
            _ = Motion.FadeOut(CommandScrim, 260);
            if (_heldAddressHome is { ActualWidth: > 0 } home && Motion.On)
            {
                StopFlight();
                await Fly(BoundsInWindow(AddressField), BoundsInWindow(home), AddressBox.FontSize, _homeFontSize, outward: false);
            }
            if (turn != _commandTurn) return;
            _commandOpen = false;
            _commandClosing = false;
            PlaceAddressField();
            StopFlight();
        });
    }

    /// Gone at once, without motion: another tab came to the front.
    void EndCommandAddressAtOnce()
    {
        if (!_commandOpen) return;
        _commandTurn++;
        _commandOpen = false;
        _commandClosing = false;
        StopFlight();
        CommandOverlay.Visibility = Visibility.Collapsed;
        Motion.Rest(CommandScrim);
        Motion.Rest(CommandAddressHome);
    }

    /// The field, laid out in the panel, carried between from and to: outward, it
    /// starts at from (its place) and lands where it is (to); homeward, it starts
    /// where it is (from) and ends over its place (to), where it's then put. It stays
    /// centred in the panel across, and its top stays put, so it only has to be
    /// moved by the gap between the two places as it grows or shrinks.
    Task Fly(Rect from, Rect to, double fromFont, double toFont, bool outward)
    {
        // The panel's own spot for the field is the one laid out; the other end is an offset from it.
        var laid = outward ? to : from;
        var other = outward ? from : to;
        var gap = new Vector3(
            (float)(other.X + other.Width / 2 - (laid.X + laid.Width / 2)),
            (float)(other.Y - laid.Y), 0);
        AddressField.StartAnimation(Motion.Vector("Translation", outward ? gap : Vector3.Zero,
            outward ? Vector3.Zero : gap, FlightMs, 0, Motion.Out()));

        var board = new Storyboard();
        board.Children.Add(Eased(AddressField, "Width", from.Width, to.Width));
        board.Children.Add(Eased(AddressField, "Height", from.Height, to.Height));
        board.Children.Add(Eased(AddressBox, "FontSize", fromFont, toFont));
        var done = new TaskCompletionSource();
        board.Completed += (_, _) =>
        {
            done.TrySetResult();
            // Out in the middle: its own sizes from here on (the panel's width, 52 high).
            if (outward && _flight == board) StopFlight();
        };
        _flight = board;
        GroundBigField();
        board.Begin();
        return done.Task;
    }

    /// The same curve as Motion's arrivals (fast out, long settle), so size and place move as one.
    static DoubleAnimationUsingKeyFrames Eased(DependencyObject target, string property, double from, double to)
    {
        var a = new DoubleAnimationUsingKeyFrames { EnableDependentAnimation = true };
        a.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.Zero), Value = from });
        a.KeyFrames.Add(new SplineDoubleKeyFrame
        {
            KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(FlightMs)),
            Value = to,
            KeySpline = new KeySpline { ControlPoint1 = new Point(0.2, 0.8), ControlPoint2 = new Point(0.2, 1) },
        });
        Storyboard.SetTarget(a, target);
        Storyboard.SetTargetProperty(a, property);
        return a;
    }

    /// Any flight ended: the field at its own sizes, where layout has it.
    void StopFlight()
    {
        if (_flight is { } board)
        {
            _flight = null;
            board.Stop();
            GroundBigField();
        }
        Motion.Place(AddressField, Vector3.Zero);
    }

    Rect BoundsInWindow(FrameworkElement e) =>
        e.TransformToVisual(Root).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));

    void OnCommandOverlayTapped(object sender, TappedRoutedEventArgs e)
    {
        e.Handled = true;
        if (_tabs.Selected is { Url.Length: > 0 } tab) _pages.Focus(tab);
        CloseCommandAddress();
    }

    /// A little above the page's middle, so the suggestions have room below.
    void OnCommandOverlaySizeChanged(object sender, SizeChangedEventArgs e) =>
        CommandAddressHome.Margin = new Thickness(24, Math.Max(24, e.NewSize.Height * 0.2), 24, 0);

    /// The field's place keeps its size while the field is away, with nothing in it:
    /// no outline, and the glow under it (up top) fades, so there's only ever one field.
    void HoldAddressHome()
    {
        if (AddressField.Parent is not Border home || home == CommandAddressSlot) return;
        ReleaseAddressHome();
        _heldAddressHome = home;
        home.MinWidth = home.ActualWidth;
        home.MinHeight = home.ActualHeight;
        foreach (var glow in _addressGlows) glow.Show(false, 160);
    }

    void ReleaseAddressHome()
    {
        if (_heldAddressHome is not { } home) return;
        _heldAddressHome = null;
        home.MinWidth = home.MinHeight = 0;
        foreach (var glow in _addressGlows) glow.Show(true, 220);
    }
}
