using System.Runtime.CompilerServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace Dungaw.Look;

/// Mica for what opens over the window: panels, flyouts, menus and drop-down
/// lists. Windows' own MicaBackdrop turns to a flat colour when its window isn't
/// the one with the keyboard, which a flyout's never is, so this one stays Mica;
/// and it takes the mode of what it is under, which on glass can differ from the
/// window's (MainWindow.ChromeTheme).
public sealed partial class MicaGround : SystemBackdrop
{
    MicaController? _controller;
    readonly SystemBackdropConfiguration _config = new() { IsInputActive = true };

    public ElementTheme Theme
    {
        set => _config.Theme = value == ElementTheme.Dark ? SystemBackdropTheme.Dark : SystemBackdropTheme.Light;
    }

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(target, xamlRoot);
        if (!MicaController.IsSupported()) return;
        _controller ??= new MicaController();
        _controller.AddSystemBackdropTarget(target);
        _controller.SetSystemBackdropConfiguration(_config);
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        base.OnTargetDisconnected(target);
        if (_controller is null) return;
        _controller.RemoveSystemBackdropTarget(target);
        _controller.Dispose();
        _controller = null;
    }

    // The default configuration follows the window in and out of focus; this one stays active.
    protected override void OnDefaultSystemBackdropConfigurationChanged(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot) { }
}

/// look:Mica.Card="True" (the panels' style sets it): Mica inside the card, over its
/// solid colour (PanelBrush, which shows until Mica draws, and on a solid window).
/// It is in the card, not behind it, so it moves and fades with it.
/// look:Mica.List="True" (on boxes that drop a list down): Mica under a list of
/// suggestions, the panels' solid colour under a choice's.
public sealed class Mica
{
    public static readonly DependencyProperty CardProperty = DependencyProperty.RegisterAttached(
        "Card", typeof(bool), typeof(Mica), new PropertyMetadata(false, (d, e) =>
        {
            if (d is not FrameworkElement card || e.NewValue is not true) return;
            card.Loaded += (_, _) => LayUnder(card);
            if (card.IsLoaded) LayUnder(card);
        }));

    public static bool GetCard(DependencyObject o) => (bool)o.GetValue(CardProperty);
    public static void SetCard(DependencyObject o, bool value) => o.SetValue(CardProperty, value);

    public static readonly DependencyProperty ListProperty = DependencyProperty.RegisterAttached(
        "List", typeof(bool), typeof(Mica), new PropertyMetadata(false, (d, e) =>
        {
            if (d is not FrameworkElement box || e.NewValue is not true) return;
            // Its template comes with its first layout, which can be after it is loaded.
            box.Loaded += (_, _) => DressList(box);
            box.SizeChanged += (_, _) => DressList(box);
        }));

    public static bool GetList(DependencyObject o) => (bool)o.GetValue(ListProperty);
    public static void SetList(DependencyObject o, bool value) => o.SetValue(ListProperty, value);

    /// What each dressed element does when the ground or its mode changes.
    static readonly ConditionalWeakTable<FrameworkElement, Action> Paints = new();
    static readonly List<WeakReference<FrameworkElement>> Live = [];

    /// The ground changed (GlassLook.Apply).
    internal static void Refresh()
    {
        Live.RemoveAll(w => !w.TryGetTarget(out _));
        foreach (var w in Live.ToArray())
            if (w.TryGetTarget(out var element) && Paints.TryGetValue(element, out var paint)) paint();
    }

    static void Follow(FrameworkElement element, Action paint)
    {
        Paints.Add(element, paint);
        Live.Add(new WeakReference<FrameworkElement>(element));
        element.ActualThemeChanged += (_, _) => paint();
        paint();
    }

    /// Shows Mica on a SystemBackdropElement, or hides it (always, on a solid window).
    /// Hidden, it keeps its backdrop: taking the backdrop off one that is on screen
    /// crashes WinUI a moment later.
    public static void Paint(SystemBackdropElement layer, ElementTheme theme, bool on = true)
    {
        on &= GlassLook.Mica;
        if (on)
        {
            if (layer.SystemBackdrop is not MicaGround mica) layer.SystemBackdrop = mica = new MicaGround();
            mica.Theme = theme;
        }
        layer.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }

    static void LayUnder(FrameworkElement card)
    {
        if (!Paints.TryGetValue(card, out _) && Layer(card) is { } layer) Follow(card, () => Paint(layer, card.ActualTheme));
    }

    /// The layer Mica is drawn on, put into the card beneath what is in it.
    static SystemBackdropElement? Layer(FrameworkElement card)
    {
        var layer = new SystemBackdropElement { IsHitTestVisible = false };
        CornerRadius corner;
        Thickness padding;
        switch (card)
        {
            case Border border:
                (corner, padding) = (border.CornerRadius, border.Padding);
                var child = border.Child;
                border.Child = null;
                var both = new Grid();
                both.Children.Add(layer);
                if (child is not null) both.Children.Add(child);
                border.Child = both;
                break;
            case Grid grid:
                (corner, padding) = (grid.CornerRadius, grid.Padding);
                Grid.SetRowSpan(layer, Math.Max(1, grid.RowDefinitions.Count));
                Grid.SetColumnSpan(layer, Math.Max(1, grid.ColumnDefinitions.Count));
                grid.Children.Insert(0, layer);
                break;
            default:
                return null;
        }
        // To the card's edge, inside its line.
        layer.Margin = new Thickness(-padding.Left, -padding.Top, -padding.Right, -padding.Bottom);
        layer.CornerRadius = new CornerRadius(Inside(corner.TopLeft), Inside(corner.TopRight), Inside(corner.BottomRight), Inside(corner.BottomLeft));
        return layer;
    }

    static double Inside(double corner) => Math.Max(0, corner - 1);

    static void DressList(FrameworkElement box)
    {
        if (Paints.TryGetValue(box, out _)) return;
        if (VisualTree.FindChild<Popup>(box) is not { IsOpen: false, Child: Border list } popup) return;
        // A choice's list stays solid: its keys reach the box through the popup's place in it.
        bool mica = box is AutoSuggestBox && HostAtRoot(popup, box);
        Follow(box, () =>
        {
            bool on = mica && GlassLook.Mica;
            if (!on) popup.SystemBackdrop = null;
            else
            {
                if (popup.SystemBackdrop is not MicaGround ground) popup.SystemBackdrop = ground = new MicaGround();
                ground.Theme = box.ActualTheme;
            }
            if (mica) list.RequestedTheme = box.ActualTheme;
            list.Background = on ? Palette.Transparent : Palette.Brush("PanelBrush", box.ActualTheme);
        });
    }

    /// Puts a box's popup at the window's top left corner instead of in the box, and keeps
    /// it where the box wants it. WinUI draws a popup's backdrop off by as much as the
    /// popup's parent is from that corner, so in the box its list was left see-through.
    static bool HostAtRoot(Popup popup, FrameworkElement box)
    {
        // A box in a flyout isn't under the window's own content: left as it is.
        var content = box.XamlRoot?.Content is UserControl window ? window.Content : box.XamlRoot?.Content;
        if (content is not Panel root || !VisualTree.IsInside(box, root) || popup.Parent is not Panel home) return false;
        home.Children.Remove(popup);
        root.Children.Add(popup);
        // Only a popup in a window of its own can have a backdrop.
        popup.ShouldConstrainToRootBounds = false;
        double down = popup.VerticalOffset;
        bool placing = false;
        void Place()
        {
            if (!box.IsLoaded) return;
            var at = box.TransformToVisual(root).TransformPoint(new Windows.Foundation.Point(0, 0));
            placing = true;
            popup.HorizontalOffset = at.X;
            popup.VerticalOffset = at.Y + down;
            placing = false;
        }
        // The box says how far below (or above) itself the list goes.
        popup.RegisterPropertyChangedCallback(Popup.VerticalOffsetProperty, (_, _) =>
        {
            if (placing) return;
            down = popup.VerticalOffset;
            Place();
        });
        popup.RegisterPropertyChangedCallback(Popup.IsOpenProperty, (_, _) => { if (popup.IsOpen) Place(); });
        return true;
    }

    /// A grouped list's headings stay at the top while its rows pass under them, on a
    /// solid ground. On Mica they have no colour of their own to hide the rows, so
    /// they go with them.
    public static void Headings(ListView list)
    {
        void Set()
        {
            if (list.ItemsPanelRoot is ItemsStackPanel rows) rows.AreStickyGroupHeadersEnabled = !GlassLook.Mica;
        }
        list.Loaded += (_, _) => Set();
        Follow(list, Set);
    }
}
