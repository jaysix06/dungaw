using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Dungaw.Look;
using Dungaw.Store;
using Dungaw.Tabs;
using Dungaw.Transfers;
using Windows.System;

namespace Dungaw;

/// Download using Dungaw (and every download, while Settings asks where to save
/// each): the file's name, size and kind, and the folder it goes to, before it starts.
public sealed partial class DownloadAskPanel : UserControl
{
    /// What was chosen: the whole path, its folder, its kind, and whether that
    /// folder is now where files of the kind go.
    public sealed record Choice(string Path, string Folder, FileKind Kind, bool Remember);

    /// A folder from Windows' picker, or null.
    public Func<Task<string?>>? PickFolder { get; set; }
    /// Where the card flies to as the download starts (the sidebar's download
    /// card, in this panel's coordinates), or null to simply leave.
    public Func<Windows.Foundation.Point?>? FlyTarget { get; set; }
    /// What the server says about the file.
    public Func<DownloadAsk, CancellationToken, Task<RemoteFile>>? Inspect { get; set; }

    public static string DownloadsFolder =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    const string PickTag = "\u0001pick";

    TaskCompletionSource<Choice?>? _answer;
    DownloadAsk? _ask;
    DownloadPrefs _prefs = new();
    CancellationTokenSource? _inspecting;
    bool _closing, _filling, _nameTouched, _folderTouched;
    string _folder = "", _shownPath = "";
    FileKind _kind;
    int _folderIndex;

    public DownloadAskPanel()
    {
        InitializeComponent();
        var shadow = new ThemeShadow();
        shadow.Receivers.Add(ShadowCatcher);
        Card.Shadow = shadow;
        Card.Translation = new Vector3(0, 0, 48);
        Motion.Hover(GoButton, 1.04f, 0.97f);
        Motion.Hover(BrowseButton, 1.06f, 0.94f);
    }

    public bool IsOpen => Visibility == Visibility.Visible && !_closing;

    /// Shows the card for a file; the answer comes when it's started or cancelled.
    public Task<Choice?> AskAsync(DownloadAsk ask, DownloadPrefs prefs)
    {
        _answer?.TrySetResult(null);
        var answer = _answer = new TaskCompletionSource<Choice?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ask = ask;
        _prefs = prefs;
        _closing = _nameTouched = _folderTouched = false;
        _inspecting?.Cancel();
        _shownPath = "";

        _filling = true;
        NameBox.Text = ask.EnginePath is { } engine ? System.IO.Path.GetFileName(engine)
            : Uri.TryCreate(ask.Url, UriKind.Absolute, out var url) ? FileNames.Suggest(url, null, ask.MediaType) : "download";
        _filling = false;
        SiteText.Text = Domains.WithoutWww(Domains.HostOf(ask.Url));
        Motion.Rest(SizeText);
        SizeText.Text = ask.Size > 0 ? DownloadItem.Size(ask.Size) : ask.FromEngine ? "Size unknown" : "Checking size…";
        if (ask.Size <= 0 && !ask.FromEngine) Motion.Shimmer(SizeText);
        ShowKind();
        FillFolders(DefaultFolder());
        HowLine.Visibility = ask.FromEngine ? Visibility.Collapsed : Visibility.Visible;
        HowIcon.Glyph = ""; // sync
        HowText.Text = "Asking the server about the file…";

        Visibility = Visibility.Visible;
        Motion.Rest(IconGlow);
        Motion.Rest(CardHost);
        _ = Motion.FadeIn(ShadeFill, 320);
        _ = Motion.Rise(CardHost, 30);
        _ = Motion.Pop(IconTile, 140, 0.55f);
        _ = PopGlowAsync();
        Motion.Stagger([Eyebrow, NameBox, DetailsLine, SaveLabel, FolderRow, PathLine, RememberBox, HowLine], 170, 40, 12, 420);
        _ = Motion.FadeIn(Footer, 320, 380);
        DispatcherQueue.TryEnqueue(() => GoButton.Focus(FocusState.Programmatic));

        if (!ask.FromEngine && Inspect is not null) _ = InspectAsync(ask);
        return answer.Task;
    }

    async Task PopGlowAsync()
    {
        await Motion.Pop(IconGlow, 80, 0.5f, 1f, 150);
        if (IsOpen) Motion.Breathe(IconGlow, 1.08f, 7);
    }

    async Task InspectAsync(DownloadAsk ask)
    {
        var cancel = (_inspecting = new CancellationTokenSource()).Token;
        RemoteFile? file = null;
        string? problem = null;
        try { file = await Inspect!(ask, cancel); }
        catch (OperationCanceledException) { return; }
        catch (TransferProblem p) { problem = p.Message; }
        catch (Exception e) { problem = e.Message; }
        if (cancel.IsCancellationRequested || _ask != ask || !IsOpen) return;

        if (file is null)
        {
            _ = SwapText(SizeText, "Size unknown");
            ShowHow("", Capital(problem ?? "the server didn't answer") + ". Dungaw will try again when you start.");
            return;
        }
        if (!_nameTouched && file.Name != NameBox.Text)
        {
            _filling = true;
            NameBox.Text = file.Name;
            _filling = false;
            ShowKind();
            if (!_folderTouched) FillFolders(DefaultFolder());
            else ShowPath();
        }
        if (file.Size is > 0 and var size) _ = CountSize(size);
        else _ = SwapText(SizeText, "Size unknown");
        ShowHow(file.Ranges ? "" : "", file.Ranges
            ? $"Fetched over {Words.Count(_prefs.ConnectionsNow, "connection")} at once, and can be paused."
            : "One connection: this server sends the file only whole, so it can't be paused.");
    }

    void ShowHow(string glyph, string text)
    {
        HowIcon.Glyph = glyph;
        _ = SwapText(HowText, text);
        Motion.Pulse(HowIcon, 1.25f);
    }

    static string Capital(string s) => s.Length > 0 ? char.ToUpperInvariant(s[0]) + s[1..] : s;

    /// The size counts up to what the server said.
    async Task CountSize(long size)
    {
        if (!Motion.On) { Motion.Rest(SizeText); SizeText.Text = DownloadItem.Size(size); return; }
        _ = Motion.FadeIn(SizeText, 200, 0, 0.4f, 1);
        const int Steps = 14;
        for (int i = 1; i <= Steps; i++)
        {
            double t = 1 - Math.Pow(1 - i / (double)Steps, 3);
            SizeText.Text = DownloadItem.Size((long)(size * t));
            await Task.Delay(22);
        }
        SizeText.Text = DownloadItem.Size(size);
    }

    // ------------------------------------------------------------ the file

    string CleanName => FileNames.Clean(NameBox.Text);

    /// Its kind, from its name: the glyph, the words beside the size, the folder's checkbox.
    void ShowKind()
    {
        var kind = FileKinds.Of(CleanName);
        bool changed = kind != _kind;
        _kind = kind;
        KindIcon.Glyph = kind switch
        {
            FileKind.Compressed => "",
            FileKind.Music => "",
            FileKind.Pictures => "",
            FileKind.Programs => "",
            FileKind.Video => "",
            _ => "",
        };
        KindText.Text = FileKinds.Describe(CleanName);
        KindDot.Visibility = KindText.Visibility = Visibility.Visible;
        RememberBox.Content = $"Always save {FileKinds.Plural(kind)} here";
        if (changed && IsOpen) Motion.Pulse(IconTile, 1.08f);
    }

    void OnNameChanged(object sender, TextChangedEventArgs e)
    {
        if (_filling) return;
        _nameTouched = true;
        var before = _kind;
        ShowKind();
        if (_kind != before && !_folderTouched) FillFolders(DefaultFolder());
        else ShowPath();
        GoButton.IsEnabled = CleanName.Length > 0;
    }

    void OnNameKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        Go();
        e.Handled = true;
    }

    // ------------------------------------------------------------ the folder

    string? Remembered(FileKind kind) =>
        _prefs.Folders.TryGetValue(kind.ToString(), out var f) && Directory.Exists(f) ? f : null;

    string DefaultFolder() =>
        Remembered(_kind)
        ?? (_ask?.EnginePath is { } engine && System.IO.Path.GetDirectoryName(engine) is { Length: > 0 } dir ? dir : DownloadsFolder);

    /// The folders to choose from: the kind's own, where the engine meant to save it,
    /// Downloads, then the last few used; and Windows' picker at the end.
    void FillFolders(string select)
    {
        _filling = true;
        var folders = new List<string>();
        void Add(string? f)
        {
            if (f is { Length: > 0 } && !folders.Contains(f, StringComparer.OrdinalIgnoreCase)) folders.Add(f);
        }
        Add(Remembered(_kind));
        if (_ask?.EnginePath is { } engine) Add(System.IO.Path.GetDirectoryName(engine));
        Add(DownloadsFolder);
        foreach (var f in _prefs.RecentFolders.Where(Directory.Exists)) Add(f);
        Add(select);

        FolderBox.Items.Clear();
        foreach (var f in folders) FolderBox.Items.Add(FolderItem(f));
        FolderBox.Items.Add(new ComboBoxItem
        {
            Tag = PickTag,
            Content = Row("", "Choose another folder…", muted: true),
        });
        _folderIndex = folders.FindIndex(f => string.Equals(f, select, StringComparison.OrdinalIgnoreCase));
        FolderBox.SelectedIndex = _folderIndex;
        _folder = select;
        _filling = false;
        ShowPath();
    }

    ComboBoxItem FolderItem(string folder)
    {
        bool downloads = string.Equals(folder, DownloadsFolder, StringComparison.OrdinalIgnoreCase);
        var name = downloads ? "Downloads" : System.IO.Path.GetFileName(folder.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : folder;
        var item = new ComboBoxItem { Tag = folder, Content = Row(downloads ? "" : "", name, muted: false) };
        ToolTipService.SetToolTip(item, folder);
        return item;
    }

    static StackPanel Row(string glyph, string text, bool muted)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        row.Children.Add(new FontIcon { Glyph = glyph, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
        var words = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        if (muted) words.Foreground = (Brush)Application.Current.Resources["MutedTextBrush"];
        row.Children.Add(words);
        return row;
    }

    async void OnFolderChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || FolderBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        if (tag != PickTag)
        {
            _folderTouched = true;
            _folderIndex = FolderBox.SelectedIndex;
            _folder = tag;
            ShowPath();
            return;
        }
        // Back to what was chosen while the picker is up; the picked folder comes in after.
        _filling = true;
        FolderBox.SelectedIndex = _folderIndex;
        _filling = false;
        await Browse();
    }

    void OnBrowseClick(object sender, RoutedEventArgs e) => _ = Browse();

    async Task Browse()
    {
        if (PickFolder is null) return;
        string? picked = null;
        try { picked = await PickFolder(); }
        catch (Exception ex) { App.Debug("download folder: " + ex.Message); }
        if (picked is null || !IsOpen) return;
        _folderTouched = true;
        FillFolders(picked);
        Motion.Pulse(FolderRow, 1.02f);
    }

    /// The whole path it'll be saved at, and a word if that name is taken there.
    void ShowPath()
    {
        var path = System.IO.Path.Combine(_folder, CleanName.Length > 0 ? CleanName : "…");
        if (path != _shownPath)
        {
            if (_shownPath.Length == 0) PathText.Text = path;
            else _ = SwapText(PathText, path);
            _shownPath = path;
        }
        string? taken = null;
        try
        {
            if (CleanName.Length > 0 && File.Exists(path))
                taken = $"There's a file with this name there already: it'll be saved as {System.IO.Path.GetFileName(FileNames.Unique(path))}.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        if (taken is not null) TakenText.Text = taken;
        Motion.Toggle(TakenText, taken is not null, x => Motion.FadeUp(x, 0, -6, 260), 140);
        RememberBox.IsChecked = Remembered(_kind) is { } r && string.Equals(r, _folder, StringComparison.OrdinalIgnoreCase);
    }

    static async Task SwapText(TextBlock text, string to)
    {
        if (!Motion.On) { text.Text = to; return; }
        await Motion.FadeIn(text, 90, 0, 1, 0);
        text.Text = to;
        await Motion.FadeIn(text, 200, 0, 0, 1);
    }

    // ------------------------------------------------------------ going

    void OnGoClick(object sender, RoutedEventArgs e) => Go();
    void OnCancelClick(object sender, RoutedEventArgs e) => Close(null);
    void OnShadeTapped(object sender, TappedRoutedEventArgs e) => Close(null);

    void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape) { Close(null); e.Handled = true; }
    }

    void Go()
    {
        var name = CleanName;
        if (name.Length == 0) { Motion.Shake(NameBox); return; }
        if (!Directory.Exists(_folder))
        {
            try { Directory.CreateDirectory(_folder); }
            catch (Exception) { Motion.Shake(FolderRow); return; }
        }
        var path = System.IO.Path.Combine(_folder, name);
        // The engine would write over a file of the same name; Dungaw's own fetch finds another itself.
        if (_ask?.FromEngine == true) path = FileNames.Unique(path);
        Close(new Choice(path, _folder, _kind, RememberBox.IsChecked == true));
    }

    async void Close(Choice? choice)
    {
        if (_closing || Visibility != Visibility.Visible) return;
        _closing = true;
        _inspecting?.Cancel();
        _answer?.TrySetResult(choice);
        _ = Motion.FadeOut(ShadeFill, 320);
        if (choice is not null && FlyTarget?.Invoke() is { } target && CardHost.ActualWidth > 0)
        {
            var middle = CardHost.TransformToVisual(this)
                .TransformPoint(new Windows.Foundation.Point(CardHost.ActualWidth / 2, CardHost.ActualHeight / 2));
            await Motion.FlyTo(CardHost, (float)(target.X - middle.X), (float)(target.Y - middle.Y));
        }
        else await Motion.Leave(CardHost, 260);
        if (!_closing) return; // opened again meanwhile
        Visibility = Visibility.Collapsed;
        Motion.Rest(CardHost);
        Motion.Rest(IconGlow);
        _closing = false;
    }
}
