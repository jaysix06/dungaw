using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Web.WebView2.Core;
using Dungaw.Look;
using Dungaw.Store;
using Dungaw.Tabs;
using Windows.Graphics;

namespace Dungaw;

/// A window a page asked for with a size or place of its own (Messenger's audio
/// or video call, a sign-in window), as in other browsers: its own small window
/// with the page's title and site above it, and its own question when the page
/// asks for the camera or the microphone. It closes when the page closes it.
public sealed class PopupWindow : Window
{
    public Tab Tab { get; }
    public Tab Opener { get; }

    readonly Grid _root = new();
    readonly Grid _host = new();
    readonly TextBlock _title = new() { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _site = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    readonly Grid _titleBar = new() { Height = 36, Padding = new Thickness(12, 0, 0, 0), ColumnSpacing = 8, Background = Palette.Transparent };
    readonly Border _askBar;
    readonly TextBlock _askText = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
    readonly Queue<(CoreWebView2PermissionRequestedEventArgs Args, Windows.Foundation.Deferral Deferral, Action<CoreWebView2PermissionRequestedEventArgs, bool> Answer)> _asks = new();
    WebView2? _view;
    bool _closed;

    public PopupWindow(Tab opener, Tab tab, ElementTheme theme)
    {
        Opener = opener;
        Tab = tab;
        Title = Domains.HostOf(tab.Url) is { Length: > 0 } host ? host : AppInfo.Name;
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Standard;
        try { AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Dungaw.ico")); }
        catch (Exception) { /* the window's own icon, then */ }
        SystemBackdrop = Microsoft.UI.Composition.SystemBackdrops.MicaController.IsSupported() ? new MicaBackdrop() : new DesktopAcrylicBackdrop();

        _root.RequestedTheme = theme;
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition());

        // Above the page: a lock for a secure page, its site, then its title.
        _titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _titleBar.ColumnDefinitions.Add(new ColumnDefinition());
        _titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        var lockIcon = new FontIcon { Glyph = "", FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        lockIcon.Foreground = Palette.Brush("MutedTextBrush", theme);
        _site.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        _title.Foreground = Palette.Brush("MutedTextBrush", theme);
        Grid.SetColumn(_site, 1);
        Grid.SetColumn(_title, 2);
        _titleBar.Children.Add(lockIcon);
        _titleBar.Children.Add(_site);
        _titleBar.Children.Add(_title);
        _root.Children.Add(_titleBar);

        // The page asks for something: the question here, in its own window.
        var allow = new Button { Content = "Allow", Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        var block = new Button { Content = "Block" };
        allow.Click += (_, _) => AnswerAsk(true);
        block.Click += (_, _) => AnswerAsk(false);
        var askRow = new Grid { ColumnSpacing = 10 };
        askRow.ColumnDefinitions.Add(new ColumnDefinition());
        askRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        askRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(allow, 1);
        Grid.SetColumn(block, 2);
        askRow.Children.Add(_askText);
        askRow.Children.Add(allow);
        askRow.Children.Add(block);
        _askBar = new Border
        {
            Child = askRow, Padding = new Thickness(14, 8, 10, 8), Margin = new Thickness(8, 0, 8, 6),
            CornerRadius = (CornerRadius)Application.Current.Resources["CardCorner"],
            Background = Palette.Brush("PanelBrush", theme), BorderBrush = Palette.Brush("PanelBorderBrush", theme),
            BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed,
        };
        Grid.SetRow(_askBar, 1);
        _root.Children.Add(_askBar);

        Grid.SetRow(_host, 2);
        _root.Children.Add(_host);
        Content = new UserControl { Content = _root, FontFamily = (FontFamily)Application.Current.Resources["UiFont"], IsTabStop = false };
        SetTitleBar(_titleBar);

        var bar = AppWindow.TitleBar;
        bar.ButtonForegroundColor = Palette.ColorOf("TextBrush", theme);
        bar.ButtonHoverBackgroundColor = Palette.ColorOf("ListViewItemBackgroundSelected", theme);
        bar.ButtonHoverForegroundColor = bar.ButtonForegroundColor;
        bar.ButtonPressedBackgroundColor = Palette.ColorOf("ListViewItemBackgroundSelectedPressed", theme);
        bar.ButtonInactiveForegroundColor = Palette.ColorOf("MutedTextBrush", theme);
        bar.ButtonBackgroundColor = bar.ButtonInactiveBackgroundColor = Colors.Transparent;

        Closed += (_, _) =>
        {
            _closed = true;
            // Anything still asked is refused: there's no page left to answer.
            while (_asks.Count > 0) { var (a, d, _) = _asks.Dequeue(); a.State = CoreWebView2PermissionState.Deny; d.Complete(); }
            try { _view?.Close(); } catch (Exception) { /* already gone */ }
        };
    }

    /// The panel the page goes in (Pages.HostWindowAsync puts it there).
    public Panel Host => _host;

    /// Sized and placed as the page asked (in its own pixels), within the screen
    /// the main window is on; with no place, over the middle of the main window.
    public void Place(CoreWebView2WindowFeatures f, RectInt32 over, double scale)
    {
        const double Bar = 36;
        double w = f.HasSize && f.Width > 0 ? f.Width : 800, h = (f.HasSize && f.Height > 0 ? f.Height : 600) + Bar;
        var area = DisplayArea.GetFromRect(over, DisplayAreaFallback.Nearest).WorkArea;
        int width = Math.Min((int)(w * scale), area.Width), height = Math.Min((int)(h * scale), area.Height);
        int x = f.HasPosition ? area.X + (int)(f.Left * scale) : over.X + (over.Width - width) / 2;
        int y = f.HasPosition ? area.Y + (int)(f.Top * scale) : over.Y + (over.Height - height) / 2;
        x = Math.Clamp(x, area.X, area.X + area.Width - width);
        y = Math.Clamp(y, area.Y, area.Y + area.Height - height);
        AppWindow.MoveAndResize(new RectInt32(x, y, width, height));
    }

    /// The page is in: its title and site follow it, and it closes the window when it closes.
    public void Show(WebView2 view)
    {
        _view = view;
        var core = view.CoreWebView2;
        void Describe()
        {
            if (_closed) return;
            var title = core.DocumentTitle;
            var host = Domains.WithoutWww(Domains.HostOf(core.Source));
            _title.Text = title;
            _site.Text = host;
            Title = title.Length > 0 ? title : host.Length > 0 ? host : AppInfo.Name;
            _titleBar.Children[0].Visibility = Domains.IsHttps(core.Source) ? Visibility.Visible : Visibility.Collapsed;
        }
        core.DocumentTitleChanged += (_, _) => Describe();
        core.SourceChanged += (_, _) => Describe();
        Describe();
        _ = Motion.FadeIn(view, 240);
        view.Focus(FocusState.Programmatic);
    }

    /// The page asks for something nothing has decided yet: asked here, answer remembered by answer.
    public void Ask(CoreWebView2PermissionRequestedEventArgs e, Windows.Foundation.Deferral deferral, string question,
        Action<CoreWebView2PermissionRequestedEventArgs, bool> answer)
    {
        if (_closed) { e.State = CoreWebView2PermissionState.Deny; deferral.Complete(); return; }
        _asks.Enqueue((e, deferral, answer));
        if (_asks.Count == 1) ShowAsk(question);
        else _pendingQuestions.Enqueue(question);
    }

    readonly Queue<string> _pendingQuestions = new();

    void ShowAsk(string question)
    {
        _askText.Text = question;
        if (_askBar.Visibility != Visibility.Visible)
        {
            _askBar.Visibility = Visibility.Visible;
            _ = Motion.FadeUp(_askBar, 0, -8, 300);
        }
    }

    void AnswerAsk(bool allow)
    {
        if (_asks.Count == 0) return;
        var (e, deferral, answer) = _asks.Dequeue();
        answer(e, allow);
        deferral.Complete();
        if (_pendingQuestions.Count > 0) ShowAsk(_pendingQuestions.Dequeue());
        else _askBar.Visibility = Visibility.Collapsed;
    }
}
