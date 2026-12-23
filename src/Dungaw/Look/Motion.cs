using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace Dungaw.Look;

/// Motion for the whole window, on the composition thread: an element's Opacity,
/// Translation and Scale, as UIElement offers them to composition animations, so
/// it stays smooth however busy the window is. A new animation on a property
/// replaces the one running, so quick clicks never stack. With Windows' animation
/// effects off (Accessibility › Visual effects), everything lands where it ends.
public static class Motion
{
    static readonly Windows.UI.ViewManagement.UISettings Ui = new();

    public static bool On
    {
        get
        {
            try { return Ui.AnimationsEnabled; }
            catch (Exception) { return true; }
        }
    }

    static Compositor C => CompositionTarget.GetCompositorForCurrentThread();

    /// Fast out, long settle: things arrive and come to rest.
    internal static CompositionEasingFunction Out() => C.CreateCubicBezierEasingFunction(new(0.2f, 0.8f), new(0.2f, 1f));
    /// Slow start, quick finish: things leaving.
    static CompositionEasingFunction In() => C.CreateCubicBezierEasingFunction(new(0.4f, 0f), new(1f, 1f));
    /// Ease in and out, for things that drift.
    internal static CompositionEasingFunction InOut() => C.CreateCubicBezierEasingFunction(new(0.45f, 0f), new(0.55f, 1f));
    /// A soft start and a long, even settle: large surfaces moving together (the side and the page).
    internal static CompositionEasingFunction Drawer() => C.CreateCubicBezierEasingFunction(new(0.2f, 0f), new(0f, 1f));

    /// The window's durations, in milliseconds: a small thing going (a ring, a
    /// row), a panel going, a fade in, and a card or screen settling.
    public const int Quick = 120, Exit = 160, Fade = 200, Settle = 320;

    /// The springs' feel: how bouncy (lower is more) and how quick a swing.
    const float RiseDamping = 0.75f;
    const int RisePeriodMs = 60;

    static int Ms(int ms) => On ? ms : 1;

    /// Waits as long as a beat of motion takes, or not at all with animation effects off.
    public static Task Wait(int ms, int withoutMotion = 0) => Task.Delay(On ? ms : withoutMotion);
    static TimeSpan T(int ms) => TimeSpan.FromMilliseconds(Math.Max(1, Ms(ms)));

    internal static ScalarKeyFrameAnimation Scalar(string target, float from, float to, int ms, int delay, CompositionEasingFunction ease)
    {
        var a = C.CreateScalarKeyFrameAnimation();
        a.Target = target;
        a.InsertKeyFrame(0, from);
        a.InsertKeyFrame(1, to, ease);
        a.Duration = T(ms);
        a.DelayTime = TimeSpan.FromMilliseconds(On ? delay : 0);
        a.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        return a;
    }

    internal static Vector3KeyFrameAnimation Vector(string target, Vector3 from, Vector3 to, int ms, int delay, CompositionEasingFunction ease)
    {
        var a = C.CreateVector3KeyFrameAnimation();
        a.Target = target;
        a.InsertKeyFrame(0, from);
        a.InsertKeyFrame(1, to, ease);
        a.Duration = T(ms);
        a.DelayTime = TimeSpan.FromMilliseconds(On ? delay : 0);
        a.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        return a;
    }

    /// Scale about the element's middle, whatever its size becomes.
    static void CenterScale(UIElement e)
    {
        var center = C.CreateExpressionAnimation("Vector3(this.Target.ActualSize.X * 0.5, this.Target.ActualSize.Y * 0.5, 0)");
        center.Target = "CenterPoint";
        e.StartAnimation(center);
    }

    internal static Task Done(int delay, int ms) => On ? Task.Delay(delay + ms) : Task.CompletedTask;

    // ------------------------------------------------------------ arriving and leaving

    /// Fades in while rising into place.
    public static Task FadeUp(UIElement e, int delay = 0, float distance = 16, int ms = 420)
    {
        e.StartAnimation(Scalar("Opacity", 0, 1, ms, delay, Out()));
        e.StartAnimation(Vector("Translation", new(0, distance, 0), Vector3.Zero, ms, delay, Out()));
        return Done(delay, ms);
    }

    /// FadeUp on each in turn: card grids, tiles and chips come in as a wave.
    public static int Stagger(IEnumerable<UIElement> elements, int delay = 0, int step = 45, float distance = 16, int ms = 420)
    {
        int i = 0;
        foreach (var e in elements) _ = FadeUp(e, delay + step * i++, distance, ms);
        return delay + step * Math.Max(0, i - 1) + ms;
    }

    /// Slides in sideways from dx, fading in: the incoming half of moving between screens.
    public static Task SlideIn(UIElement e, float dx, int ms = 320, int delay = 0)
    {
        e.StartAnimation(Scalar("Opacity", 0, 1, ms, delay, Out()));
        e.StartAnimation(Vector("Translation", new(dx, 0, 0), Vector3.Zero, ms, delay, Out()));
        return Done(delay, ms);
    }

    /// Slides out by dx, dy, fading out: the outgoing half.
    public static Task SlideOut(UIElement e, float dx, float dy = 0, int ms = 180)
    {
        e.StartAnimation(Scalar("Opacity", 1, 0, ms, 0, In()));
        e.StartAnimation(Vector("Translation", Vector3.Zero, new(dx, dy, 0), ms, 0, In()));
        return Done(0, ms);
    }

    public static Task FadeIn(UIElement e, int ms = 280, int delay = 0, float from = 0, float to = 1)
    {
        e.StartAnimation(Scalar("Opacity", from, to, ms, delay, Out()));
        return Done(delay, ms);
    }

    public static Task FadeOut(UIElement e, int ms = Fade, int delay = 0)
    {
        e.StartAnimation(Scalar("Opacity", 1, 0, ms, delay, In()));
        return Done(delay, ms);
    }

    /// Fades to an opacity from wherever it is now.
    public static void FadeTo(UIElement e, float to, int ms = 420)
    {
        var a = C.CreateScalarKeyFrameAnimation();
        a.Target = "Opacity";
        a.InsertExpressionKeyFrame(0, "this.StartingValue");
        a.InsertKeyFrame(1, to, Out());
        a.Duration = T(ms);
        e.StartAnimation(a);
    }

    /// Moves to a translation from wherever it is now.
    public static void MoveTo(UIElement e, Vector3 to, int ms = 600)
    {
        var a = C.CreateVector3KeyFrameAnimation();
        a.Target = "Translation";
        a.InsertExpressionKeyFrame(0, "this.StartingValue");
        a.InsertKeyFrame(1, to, Out());
        a.Duration = T(ms);
        e.StartAnimation(a);
    }

    /// Layout has just moved it dx to the left (or right, when negative): it carries
    /// on from where it was on screen, moving into its new place. If it was already
    /// moving, it continues from where it was, so a quick second change has no jump.
    public static Task Carry(UIElement e, float dx, int ms = Drawn)
    {
        var a = C.CreateVector3KeyFrameAnimation();
        a.Target = "Translation";
        a.InsertExpressionKeyFrame(0, "this.StartingValue + Vector3(" + dx.ToString(System.Globalization.CultureInfo.InvariantCulture) + ", 0, 0)");
        a.InsertKeyFrame(1, Vector3.Zero, Drawer());
        a.Duration = T(ms);
        e.StartAnimation(a);
        return Done(0, ms);
    }

    /// Slides sideways to x from wherever it is now, as Carry moves things beside it.
    public static Task DrawTo(UIElement e, float x, int ms = Drawn)
    {
        var a = C.CreateVector3KeyFrameAnimation();
        a.Target = "Translation";
        a.InsertExpressionKeyFrame(0, "this.StartingValue");
        a.InsertKeyFrame(1, new(x, 0, 0), Drawer());
        a.Duration = T(ms);
        e.StartAnimation(a);
        return Done(0, ms);
    }

    /// Fades in while settling to its size from a little smaller (or larger), about
    /// its middle: a whole surface arriving, such as the page going full screen.
    public static Task SettleIn(UIElement e, float from, int ms = 420, int delay = 0)
    {
        CenterScale(e);
        e.StartAnimation(Scalar("Opacity", 0, 1, ms, delay, Out()));
        e.StartAnimation(Vector("Scale", new(from, from, 1), Vector3.One, ms, delay, Drawer()));
        return Done(delay, ms);
    }

    /// Settles to its size from a little smaller (or larger), about its middle,
    /// without fading: a surface already on screen coming into focus.
    public static Task SettleScale(UIElement e, float from, int ms = 420)
    {
        CenterScale(e);
        e.StartAnimation(Vector("Scale", new(from, from, 1), Vector3.One, ms, 0, Drawer()));
        return Done(0, ms);
    }

    /// How long the side and the page take to move together.
    public const int Drawn = 360;

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UIElement, object> HandedOut = new();

    /// The element's own composition visual, for work of its own (a clip cut to the
    /// card's corners). Once handed out, the element refuses Translation and Scale
    /// animations, so Rest leaves those alone on it rather than throwing.
    public static Visual HandOut(UIElement e)
    {
        HandedOut.AddOrUpdate(e, true);
        return Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(e);
    }

    /// Where an element rests: fully shown, in place, at its size.
    public static void Rest(UIElement e)
    {
        try
        {
            e.StartAnimation(Scalar("Opacity", 1, 1, 1, 0, Out()));
            // Handed out (the page card's parts, cut to its corners): never moved by these either.
            if (HandedOut.TryGetValue(e, out _)) return;
            e.StartAnimation(Vector("Translation", Vector3.Zero, Vector3.Zero, 1, 0, Out()));
            e.StartAnimation(Vector("Scale", Vector3.One, Vector3.One, 1, 0, Out()));
        }
        catch (UnauthorizedAccessException) { }
    }

    /// Hidden, ready for an entrance.
    public static void Hide(UIElement e) => e.StartAnimation(Scalar("Opacity", 0, 0, 1, 0, Out()));

    // ------------------------------------------------------------ springs

    /// Springs to a scale from wherever it is: hover and press.
    static void SpringScale(UIElement e, float to, float damping = 0.6f, int periodMs = 50)
    {
        CenterScale(e);
        if (!On) { e.StartAnimation(Vector("Scale", new(to), new(to), 1, 0, Out())); return; }
        var s = C.CreateSpringVector3Animation();
        s.Target = "Scale";
        s.FinalValue = new Vector3(to, to, 1);
        s.DampingRatio = damping;
        s.Period = TimeSpan.FromMilliseconds(periodMs);
        e.StartAnimation(s);
    }

    /// Grows from `from` to full size with a little overshoot, fading in: badges,
    /// icons and buttons that arrive.
    public static Task Pop(UIElement e, int delay = 0, float from = 0.6f, float damping = 0.55f, int periodMs = 55)
    {
        CenterScale(e);
        e.StartAnimation(Scalar("Opacity", 0, 1, 200, delay, Out()));
        if (!On) { e.StartAnimation(Vector("Scale", Vector3.One, Vector3.One, 1, 0, Out())); return Task.CompletedTask; }
        var s = C.CreateSpringVector3Animation();
        s.Target = "Scale";
        s.InitialValue = new Vector3(from, from, 1);
        s.FinalValue = Vector3.One;
        s.DampingRatio = damping;
        s.Period = TimeSpan.FromMilliseconds(periodMs);
        s.DelayTime = TimeSpan.FromMilliseconds(delay);
        s.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        e.StartAnimation(s);
        return Done(delay, 450);
    }

    /// Shrinks away and fades: a badge un-chosen.
    public static Task Unpop(UIElement e, int ms = 160)
    {
        CenterScale(e);
        e.StartAnimation(Scalar("Opacity", 1, 0, ms, 0, In()));
        e.StartAnimation(Vector("Scale", Vector3.One, new(0.6f, 0.6f, 1), ms, 0, In()));
        return Done(0, ms);
    }

    /// The card rising into view: from a little lower and smaller, settling with a spring.
    public static Task Rise(UIElement e, int delay = 0)
    {
        CenterScale(e);
        e.StartAnimation(Scalar("Opacity", 0, 1, 360, delay, Out()));
        if (!On)
        {
            e.StartAnimation(Vector("Translation", Vector3.Zero, Vector3.Zero, 1, 0, Out()));
            e.StartAnimation(Vector("Scale", Vector3.One, Vector3.One, 1, 0, Out()));
            return Task.CompletedTask;
        }
        var move = C.CreateSpringVector3Animation();
        move.Target = "Translation";
        move.InitialValue = new Vector3(0, 24, 0);
        move.FinalValue = Vector3.Zero;
        move.DampingRatio = RiseDamping;
        move.Period = TimeSpan.FromMilliseconds(RisePeriodMs);
        move.DelayTime = TimeSpan.FromMilliseconds(delay);
        move.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        e.StartAnimation(move);
        var scale = C.CreateSpringVector3Animation();
        scale.Target = "Scale";
        scale.InitialValue = new Vector3(0.96f, 0.96f, 1);
        scale.FinalValue = Vector3.One;
        scale.DampingRatio = RiseDamping;
        scale.Period = TimeSpan.FromMilliseconds(RisePeriodMs);
        scale.DelayTime = TimeSpan.FromMilliseconds(delay);
        scale.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        e.StartAnimation(scale);
        return Done(delay, 480);
    }

    /// The card going: a touch larger, fading out.
    public static Task Leave(UIElement e, int ms = 300)
    {
        CenterScale(e);
        e.StartAnimation(Scalar("Opacity", 1, 0, ms, 0, In()));
        e.StartAnimation(Vector("Scale", Vector3.One, new(1.04f, 1.04f, 1), ms, 0, Out()));
        return Done(0, ms);
    }

    /// A ring breaking out of something and gone: a choice made, a step done.
    public static void Ring(UIElement e, float to = 1.7f, int ms = 760, int delay = 0)
    {
        if (!On) { Hide(e); return; }
        CenterScale(e);
        e.StartAnimation(Scalar("Opacity", 0.5f, 0, ms, delay, Out()));
        e.StartAnimation(Vector("Scale", Vector3.One, new(to, to, 1), ms, delay, Out()));
    }

    /// Slides away sideways by dx, staying as solid as it is: a window's leaf opening.
    public static Task Part(UIElement e, float dx, int ms)
    {
        e.StartAnimation(Vector("Translation", Vector3.Zero, new(dx, 0, 0), ms, 0,
            C.CreateCubicBezierEasingFunction(new(0.55f, 0f), new(0.2f, 1f))));
        return Done(0, ms);
    }

    /// A quick no: side to side and still.
    public static void Shake(UIElement e)
    {
        if (!On) return;
        var a = C.CreateVector3KeyFrameAnimation();
        a.Target = "Translation";
        a.InsertKeyFrame(0.0f, Vector3.Zero);
        a.InsertKeyFrame(0.2f, new(-8, 0, 0));
        a.InsertKeyFrame(0.45f, new(7, 0, 0));
        a.InsertKeyFrame(0.7f, new(-4, 0, 0));
        a.InsertKeyFrame(1.0f, Vector3.Zero, Out());
        a.Duration = TimeSpan.FromMilliseconds(320);
        e.StartAnimation(a);
    }

    /// A single soft beat: up a little and back.
    public static void Pulse(UIElement e, float to = 1.18f)
    {
        if (!On) return;
        CenterScale(e);
        var a = C.CreateVector3KeyFrameAnimation();
        a.Target = "Scale";
        a.InsertKeyFrame(0, Vector3.One);
        a.InsertKeyFrame(0.35f, new(to, to, 1), Out());
        a.InsertKeyFrame(1, Vector3.One, InOut());
        a.Duration = TimeSpan.FromMilliseconds(520);
        e.StartAnimation(a);
    }

    // ------------------------------------------------------------ for good

    /// Drifts through the points and back, for ever, easing at each: the welcome's
    /// colours. Nothing moves with animation effects off.
    public static void Drift(UIElement e, Vector3[] points, int seconds)
    {
        if (!On || points.Length < 2) return;
        var a = C.CreateVector3KeyFrameAnimation();
        a.Target = "Translation";
        for (int i = 0; i < points.Length; i++)
            a.InsertKeyFrame(i / (float)points.Length, points[i], InOut());
        a.InsertKeyFrame(1, points[0], InOut());
        a.Duration = TimeSpan.FromSeconds(seconds);
        a.IterationBehavior = AnimationIterationBehavior.Forever;
        e.StartAnimation(a);
    }

    /// Breathes in scale between 1 and `to`, for ever.
    public static void Breathe(UIElement e, float to, int seconds)
    {
        if (!On) return;
        CenterScale(e);
        var a = C.CreateVector3KeyFrameAnimation();
        a.Target = "Scale";
        a.InsertKeyFrame(0, Vector3.One);
        a.InsertKeyFrame(0.5f, new(to, to, 1), InOut());
        a.InsertKeyFrame(1, Vector3.One, InOut());
        a.Duration = TimeSpan.FromSeconds(seconds);
        a.IterationBehavior = AnimationIterationBehavior.Forever;
        e.StartAnimation(a);
    }

    /// Sweeps sideways from one x to another, for ever: a shimmer while something is drawn.
    public static void Sweep(UIElement e, float fromX, float toX, int ms)
    {
        if (!On) return;
        var a = C.CreateVector3KeyFrameAnimation();
        a.Target = "Translation";
        a.InsertKeyFrame(0, new(fromX, 0, 0));
        a.InsertKeyFrame(1, new(toX, 0, 0), InOut());
        a.Duration = TimeSpan.FromMilliseconds(ms);
        a.IterationBehavior = AnimationIterationBehavior.Forever;
        e.StartAnimation(a);
    }

    /// A soft breath of opacity, for ever: words standing in until the real ones
    /// come ("Checking size…"). FadeIn or Rest ends it.
    public static void Shimmer(UIElement e, float low = 0.4f, int ms = 1100)
    {
        if (!On) return;
        var a = C.CreateScalarKeyFrameAnimation();
        a.Target = "Opacity";
        a.InsertKeyFrame(0, 1);
        a.InsertKeyFrame(0.5f, low, InOut());
        a.InsertKeyFrame(1, 1, InOut());
        a.Duration = TimeSpan.FromMilliseconds(ms);
        a.IterationBehavior = AnimationIterationBehavior.Forever;
        e.StartAnimation(a);
    }

    /// Shrinks while gliding off by (dx, dy), fading at the end: a card going into
    /// the place its result now lives (a download into the sidebar's card).
    public static Task FlyTo(UIElement e, float dx, float dy, float scale = 0.12f, int ms = 560)
    {
        if (!On) return Leave(e);
        CenterScale(e);
        var ease = C.CreateCubicBezierEasingFunction(new(0.55f, 0f), new(0.2f, 1f));
        var move = C.CreateVector3KeyFrameAnimation();
        move.Target = "Translation";
        move.InsertExpressionKeyFrame(0, "this.StartingValue");
        move.InsertKeyFrame(1, new(dx, dy, 0), ease);
        move.Duration = T(ms);
        e.StartAnimation(move);
        e.StartAnimation(Vector("Scale", Vector3.One, new(scale, scale, 1), ms, 0, ease));
        var fade = C.CreateScalarKeyFrameAnimation();
        fade.Target = "Opacity";
        fade.InsertKeyFrame(0, 1);
        fade.InsertKeyFrame(0.55f, 1);
        fade.InsertKeyFrame(1, 0, In());
        fade.Duration = T(ms);
        e.StartAnimation(fade);
        return Done(0, ms);
    }

    /// A text caret's blink, for ever.
    public static void Blink(UIElement e)
    {
        var a = C.CreateScalarKeyFrameAnimation();
        a.Target = "Opacity";
        a.InsertKeyFrame(0, 1);
        a.InsertKeyFrame(0.48f, 1);
        a.InsertKeyFrame(0.52f, 0);
        a.InsertKeyFrame(0.96f, 0);
        a.InsertKeyFrame(1, 1);
        a.Duration = TimeSpan.FromMilliseconds(1060);
        a.IterationBehavior = On ? AnimationIterationBehavior.Forever : AnimationIterationBehavior.Count;
        if (!On) a.IterationCount = 1;
        e.StartAnimation(a);
    }

    /// Puts it at a translation at once, ending anything moving it (a drift, a sweep).
    public static void Place(UIElement e, Vector3 at) => e.StartAnimation(Vector("Translation", at, at, 1, 0, Out()));

    // ------------------------------------------------------------ coming and going

    sealed class Showing { public int Turn; public bool Closing; }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UIElement, Showing> Shows = new();

    /// Visible and not on its way out.
    public static bool IsShown(UIElement e) =>
        e.Visibility == Visibility.Visible && !(Shows.TryGetValue(e, out var s) && s.Closing);

    /// Shows it and plays its entrance (FadeUp, Rise, Pop...). Calling it while it
    /// is leaving brings it straight back.
    public static Task Open(UIElement e, Func<UIElement, Task> enter)
    {
        var s = Shows.GetOrCreateValue(e);
        s.Turn++;
        s.Closing = false;
        if (e is FrameworkElement { Name.Length: > 0 } named) CrashWatch.Step("opened " + named.Name);
        e.Visibility = Visibility.Visible;
        return enter(e);
    }

    /// Plays its exit, then collapses it, unless it was opened again meanwhile.
    /// Collapsed, it is put back at rest, so showing it any other way still shows it.
    public static async Task Close(UIElement e, Func<UIElement, Task> exit)
    {
        if (e.Visibility != Visibility.Visible) return;
        var s = Shows.GetOrCreateValue(e);
        if (s.Closing) return;
        int turn = ++s.Turn;
        s.Closing = true;
        await exit(e);
        if (s.Turn != turn) return;
        s.Closing = false;
        e.Visibility = Visibility.Collapsed;
        Rest(e);
    }

    /// Open or Close, as show says, doing nothing if it is already so.
    public static void Toggle(UIElement e, bool show, Func<UIElement, Task> enter, Func<UIElement, Task> exit)
    {
        if (show == IsShown(e)) return;
        _ = show ? Open(e, enter) : Close(e, exit);
    }

    /// Toggle for a small thing (a loading line, a ring, a card): out with a fade.
    public static void Toggle(UIElement e, bool show, Func<UIElement, Task> enter, int outMs = Fade) =>
        Toggle(e, show, enter, x => FadeOut(x, outMs));

    // ------------------------------------------------------------ under the pointer

    /// Springs up a touch under the pointer and down when pressed: buttons, tiles.
    public static void Hover(UIElement e, float lift = 1.05f, float press = 0.92f)
    {
        e.PointerEntered += (_, _) => SpringScale(e, lift);
        e.PointerExited += (_, _) => SpringScale(e, 1);
        e.PointerCanceled += (_, _) => SpringScale(e, 1);
        e.AddHandler(UIElement.PointerPressedEvent,
            new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => SpringScale(e, press, 0.7f, 40)), true);
        e.AddHandler(UIElement.PointerReleasedEvent,
            new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => SpringScale(e, lift)), true);
    }

    // ------------------------------------------------------------ rows that make room

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UIElement, ImplicitAnimationCollection> Glides = new();

    /// Slides to wherever layout puts it next, instead of jumping: the rows below a
    /// tab that closes move up, those below a new one move down. Call it each time
    /// the element is given a new place of its own (a list container getting an
    /// item): that place is taken at once, and only moves after it glide.
    /// It works on the element's own composition visual, so don't also Fade or
    /// Move this same element: animate the content inside it.
    public static void Glide(FrameworkElement e, int ms = 220)
    {
        var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(e);
        if (!Glides.TryGetValue(e, out var set))
        {
            var move = visual.Compositor.CreateVector3KeyFrameAnimation();
            move.Target = "Offset";
            move.InsertExpressionKeyFrame(1, "this.FinalValue", Out());
            move.Duration = TimeSpan.FromMilliseconds(ms);
            set = visual.Compositor.CreateImplicitAnimationCollection();
            set["Offset"] = move;
            Glides.Add(e, set);
        }
        visual.ImplicitAnimations = null;
        void Settled(object? sender, object args)
        {
            e.LayoutUpdated -= Settled;
            e.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                () => visual.ImplicitAnimations = On ? set : null);
        }
        e.LayoutUpdated += Settled;
    }

    // ------------------------------------------------------------ layout values

    /// Width and the like aren't composition properties: these run on the UI thread,
    /// which is fine for the few small things that need them (the step pill, the
    /// Bitwarden button becoming a ring, a drawn check).
    public static Storyboard Animate(DependencyObject target, string property, double to, int ms, double? from = null,
        int delay = 0, EasingFunctionBase? ease = null)
    {
        var a = new DoubleAnimation
        {
            To = to,
            Duration = TimeSpan.FromMilliseconds(Math.Max(1, Ms(ms))),
            BeginTime = TimeSpan.FromMilliseconds(On ? delay : 0),
            EnableDependentAnimation = true,
            EasingFunction = ease ?? new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        if (from is { } f) a.From = f;
        Storyboard.SetTarget(a, target);
        Storyboard.SetTargetProperty(a, property);
        var board = new Storyboard();
        board.Children.Add(a);
        board.Begin();
        return board;
    }

    public static EasingFunctionBase Springy() => new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 };
}

/// look:Lift.On="True" (the quiet buttons' style sets it) gives an element
/// Motion.Hover: a small spring under the pointer and a press.
public sealed class Lift
{
    public static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached(
        "On", typeof(bool), typeof(Lift), new PropertyMetadata(false, (d, e) =>
        {
            if (d is UIElement element && e.NewValue is true && e.OldValue is not true) Motion.Hover(element);
        }));

    public static bool GetOn(DependencyObject o) => (bool)o.GetValue(OnProperty);
    public static void SetOn(DependencyObject o, bool value) => o.SetValue(OnProperty, value);
}
