using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Dungaw.Look;

namespace Dungaw;

/// One setting in Settings: an icon, its name, a line about it, and its control
/// at the right. A switch inside flips from anywhere on the card. Drawn by its
/// style in Design.xaml.
public sealed partial class SettingCard : ContentControl
{
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(SettingCard), new PropertyMetadata("", (d, _) => ((SettingCard)d).ShowParts()));
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(
        nameof(Header), typeof(string), typeof(SettingCard), new PropertyMetadata(""));
    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(
        nameof(Description), typeof(string), typeof(SettingCard), new PropertyMetadata("", (d, _) => ((SettingCard)d).ShowParts()));

    public string Glyph { get => (string)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public string Header { get => (string)GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public string Description { get => (string)GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }
    /// More words the search in Settings finds this card by.
    public string Keywords { get; set; } = "";

    Grid? _root;
    Border? _icon, _flash;
    TextBlock? _description;
    bool _warning, _hover;

    public SettingCard()
    {
        DefaultStyleKey = typeof(SettingCard);
        ActualThemeChanged += (_, _) => { ShowParts(); ShowHover(); };
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _root = GetTemplateChild("Root") as Grid;
        _icon = GetTemplateChild("IconBox") as Border;
        _flash = GetTemplateChild("Flash") as Border;
        _description = GetTemplateChild("DescriptionText") as TextBlock;
        if (_flash is not null) Motion.Hide(_flash);
        ShowParts();
    }

    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        // The card carries the switch's name; the switch itself is just the knob.
        if (newContent is ToggleSwitch toggle)
        {
            toggle.Header = null;
            toggle.OnContent = "";
            toggle.OffContent = "";
            toggle.MinWidth = 0;
            toggle.Margin = new Thickness(0, 0, -12, 0);
            if (!string.IsNullOrEmpty(Header)) AutomationNameOf(toggle);
        }
    }

    void AutomationNameOf(DependencyObject control) =>
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(control, Header);

    /// The description in a warning's colour (a shortcut that clashes), or back.
    public void SetWarning(bool on)
    {
        _warning = on;
        ShowParts();
    }

    void ShowParts()
    {
        if (_icon is not null) _icon.Visibility = string.IsNullOrEmpty(Glyph) ? Visibility.Collapsed : Visibility.Visible;
        if (_description is not null)
        {
            _description.Visibility = string.IsNullOrEmpty(Description) ? Visibility.Collapsed : Visibility.Visible;
            // Muted comes from the template and follows light and dark; a warning is set here.
            if (_warning) _description.Foreground = Palette.Brush("WarningTextBrush", ActualTheme);
            else _description.ClearValue(TextBlock.ForegroundProperty);
        }
        if (Content is DependencyObject control && !string.IsNullOrEmpty(Header)) AutomationNameOf(control);
    }

    ToggleSwitch? Toggle => Content as ToggleSwitch;

    protected override void OnPointerEntered(PointerRoutedEventArgs e)
    {
        base.OnPointerEntered(e);
        _hover = true;
        ShowHover();
    }

    protected override void OnPointerExited(PointerRoutedEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = false;
        ShowHover();
    }

    void ShowHover()
    {
        // Only a card that does something when clicked lights up under the pointer.
        if (Toggle is not { IsEnabled: true }) { ClearValue(BackgroundProperty); return; }
        if (_hover) Background = Palette.Brush("SettingCardHoverBrush", ActualTheme);
        else ClearValue(BackgroundProperty);
    }

    protected override void OnTapped(TappedRoutedEventArgs e)
    {
        base.OnTapped(e);
        if (e.Handled || Toggle is not { IsEnabled: true } toggle) return;
        // A tap on the switch itself already flipped it.
        if (e.OriginalSource is DependencyObject source && IsInside(source, toggle)) return;
        toggle.IsOn = !toggle.IsOn;
        e.Handled = true;
    }

    static bool IsInside(DependencyObject element, DependencyObject ancestor)
    {
        for (var e = element; e is not null; e = VisualTreeHelper.GetParent(e))
            if (e == ancestor) return true;
        return false;
    }

    /// The card a search led to: brought into view, a soft flash and a beat.
    public async void Point()
    {
        StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.3, AnimationDesired = Motion.On });
        if (_flash is null) return;
        await Task.Delay(Motion.On ? 220 : 0);
        Motion.Pulse(this, 1.015f);
        await Motion.FadeIn(_flash, 160);
        await Task.Delay(Motion.On ? 500 : 900);
        await Motion.FadeOut(_flash, 600);
    }
}
