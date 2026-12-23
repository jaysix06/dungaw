using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Dungaw.Look;
using Dungaw.Tabs;

namespace Dungaw;

/// The download running now, at the foot of the side. It shows the newest one
/// running (or the one it showed, paused there, so it can carry on), with how
/// many more are running, beside the file as Windows shows it. When the one
/// shown finishes, the card says so for a few seconds, a check on its icon,
/// then goes, or moves on to the next; one that stops says why and offers to
/// try again.
public sealed partial class DownloadCard : UserControl
{
    // Done: long enough to reach for it and drag the file out.
    static readonly TimeSpan DoneFor = TimeSpan.FromSeconds(10), StoppedFor = TimeSpan.FromSeconds(8);
    // Glyphs: pause, play, show in folder, try again; the check and the stop mark.
    const string PauseGlyph = "", PlayGlyph = "", FolderGlyph = "", RetryGlyph = "";
    const string CheckGlyph = "", StopGlyph = "";

    Downloads? _downloads;
    DownloadItem? _item;
    /// The one shown has finished or stopped, and the card is saying so.
    DownloadState? _ending;
    Debounce? _away;
    bool _over;
    /// The finished file is being dragged out: the card stays till it's dropped.
    bool _dragging;
    /// It shows a finished file, which can be dragged out.
    bool _canDrag;
    /// Where a press on the card went down, while it may still become a drag.
    Windows.Foundation.Point? _pressedAt;
    /// How far a press moves before it's a drag rather than a click.
    const double DragAfter = 6;

    /// Every download, in the Downloads panel.
    public event Action? ListRequested;
    /// A stopped download that can't carry on: start it again from its address.
    public event Action<DownloadItem>? RestartRequested;

    /// Whether it's showing a download now.
    public bool IsShowing => _item is not null;

    public DownloadCard()
    {
        InitializeComponent();
        HoverReveal.Attach(Card, CancelButton);
        Card.PointerEntered += (_, _) => Motion.FadeTo(HoverTint, 1, Motion.Quick);
        Card.PointerExited += (_, _) => Motion.FadeTo(HoverTint, 0, Motion.Fade);
        Card.PointerCanceled += (_, _) => Motion.FadeTo(HoverTint, 0, Motion.Fade);
        // An ending waits while the pointer is on the card, and goes a moment after it leaves.
        Card.PointerEntered += (_, _) => { _over = true; _away?.Cancel(); };
        // A card that comes up under a resting pointer never sees it enter: a move on it counts too.
        Card.AddHandler(PointerMovedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) =>
        {
            if (!_over) { _over = true; _away?.Cancel(); }
        }), true);
        Card.PointerExited += (_, _) => { _over = false; if (_ending is not null) Away(TimeSpan.FromSeconds(1.5)); };
        // A finished one drags out (see Draggable): handled presses too, as the body's a button.
        Card.AddHandler(PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler(OnCardPressed), true);
        Card.AddHandler(PointerMovedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler(OnCardMoved), true);
        Card.AddHandler(PointerReleasedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => OnCardLetGo()), true);
        Card.AddHandler(PointerCanceledEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => OnCardLetGo()), true);
    }

    public void Attach(Downloads downloads)
    {
        _downloads = downloads;
        downloads.ActivityChanged += Choose;
        downloads.Items.CollectionChanged += (_, _) => Choose();
        Choose();
    }

    // ------------------------------------------------------------ which one

    void Choose()
    {
        if (_downloads is null || _ending is not null) return;
        var running = _downloads.Items.FirstOrDefault(i => i.IsRunning);
        var next = running ?? (_item is { IsActive: true } kept && _downloads.Items.Contains(kept) ? kept : null);
        if (next != _item) Show(next);
        else if (_item is not null) Render();
    }

    void Show(DownloadItem? item)
    {
        bool wasShowing = _item is not null;
        if (_item is not null) _item.PropertyChanged -= OnItemChanged;
        _item = item;
        if (item is null)
        {
            _ = Motion.Close(this, e => Motion.SlideOut(e, 0, 6, Motion.Exit));
            return;
        }
        item.PropertyChanged += OnItemChanged;
        Rest();
        Render();
        PieceMap.Pieces = item.Pieces;
        if (!Motion.IsShown(this)) _ = Motion.Open(this, e => Motion.FadeUp(e, 0, 8, Motion.Settle));
        // Another download in its place: what it says comes in fresh.
        else if (wasShowing) _ = Motion.FadeUp(Body, 0, 4, 260);
    }

    void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender != _item || _item is not { } item) return;
        if (e.PropertyName == nameof(DownloadItem.Pieces)) { PieceMap.Pieces = item.Pieces; return; }
        if (e.PropertyName == nameof(DownloadItem.FileIcon)) { ShowIcon(item, fresh: true); return; }
        if (e.PropertyName != nameof(DownloadItem.State)) { if (_ending is null) Render(); return; }
        switch (item.State)
        {
            case DownloadState.Completed: End(DownloadState.Completed); break;
            case DownloadState.Interrupted: End(DownloadState.Interrupted); break;
            // It had stopped, and carries on (from the Downloads panel): so does the card.
            case DownloadState.InProgress when _ending is not null: Rest(); Render(); break;
            default: Choose(); break;
        }
    }

    // ------------------------------------------------------------ what it says

    int OthersRunning => _downloads?.Items.Count(i => i.IsRunning && i != _item) ?? 0;

    void Render()
    {
        if (_item is not { } item) return;
        NameText.Text = item.FileName;
        ShowIcon(item, fresh: false);
        int others = OthersRunning;
        StatusText.Text = item.Brief + (others > 0 ? $" · {others} more" : "");

        bool pieces = item.HasPieces;
        PieceMap.Visibility = pieces ? Visibility.Visible : Visibility.Collapsed;
        Bar.Visibility = pieces ? Visibility.Collapsed : Visibility.Visible;
        PieceMap.IsPaused = item.IsPaused;
        if (!pieces)
        {
            Bar.IsIndeterminate = item.IsIndeterminate;
            Bar.ShowPaused = item.IsPaused;
            Bar.Value = item.Progress;
        }

        ActionButton.Visibility = item.CanPause ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.Visibility = item.CanCancel ? Visibility.Visible : Visibility.Collapsed;
        SetAction(item.IsPaused ? PlayGlyph : PauseGlyph, item.IsPaused ? "Resume" : "Pause");
    }

    /// The file as Windows shows it (its kind's icon, its own, or the picture it
    /// is), else the glyph for its kind. fresh: it has just been read, so it comes in.
    void ShowIcon(DownloadItem item, bool fresh)
    {
        if (item.FileIcon is null) item.LoadIconAsync();
        KindIcon.Glyph = item.KindGlyph;
        var picture = item.ShowsPicture ? item.FileIcon : null;
        var icon = item.ShowsIcon ? item.FileIcon : null;
        bool changed = PictureImage.Source != picture || IconImage.Source != icon;
        PictureImage.Source = picture;
        IconImage.Source = icon;
        PictureImage.Visibility = picture is null ? Visibility.Collapsed : Visibility.Visible;
        IconImage.Visibility = icon is null ? Visibility.Collapsed : Visibility.Visible;
        KindIcon.Visibility = item.ShowKindGlyph ? Visibility.Visible : Visibility.Collapsed;
        if (fresh && changed) _ = Motion.Pop(IconTile, 0, 0.85f);
    }

    void SetAction(string glyph, string tip)
    {
        ActionButton.Content = glyph;
        ToolTipService.SetToolTip(ActionButton, tip);
        AutomationProperties.SetName(ActionButton, tip);
    }

    void SetBody(string tip)
    {
        ToolTipService.SetToolTip(Body, tip);
        AutomationProperties.SetName(Body, tip);
    }

    /// Back to how a running download looks.
    void Rest()
    {
        _ending = null;
        _away?.Cancel();
        Draggable(false);
        EndBadge.Visibility = Visibility.Collapsed;
        _ = Motion.Open(BarBox, e => { Motion.Rest(e); return Task.CompletedTask; });
        Motion.Rest(IconTile);
        SetBody("Show downloads");
    }

    // ------------------------------------------------------------ the ending

    /// The one shown finished, or stopped: the bar gives way, a check (or a stop
    /// mark) comes onto the file's icon, and the card says so, then goes.
    void End(DownloadState how)
    {
        if (_item is not { } item) return;
        _ending = how;
        bool done = how == DownloadState.Completed;
        StatusText.Text = item.Brief;
        _ = Motion.FadeIn(StatusText, 260, 0, 0.2f);

        _ = Motion.Close(BarBox, e => Motion.FadeOut(e, 220));
        // Finished: its own icon, or the picture it is, in place of its kind's.
        if (done) item.LoadIconAsync();
        EndIcon.Glyph = done ? CheckGlyph : StopGlyph;
        EndBadge.Visibility = Visibility.Visible;
        _ = Motion.Pop(EndBadge, 80, 0.4f);

        CancelButton.Visibility = Visibility.Collapsed;
        ActionButton.Visibility = Visibility.Visible;
        if (done) SetAction(FolderGlyph, "Show in folder");
        else SetAction(RetryGlyph, "Try again");
        _ = Motion.Pop(ActionButton, 160, 0.7f);
        SetBody(done ? $"Open {item.FileName}, or drag it into another app" : "Show downloads");
        // Finished: the file can be dragged out, into a chat or a folder.
        Draggable(done);

        Away(done ? DoneFor : StoppedFor);
    }

    void Away(TimeSpan after)
    {
        _away?.Cancel();
        _away = new Debounce(DispatcherQueue, after, () =>
        {
            // Not while it's under the pointer, held down, or being dragged out.
            if (_over || _pressedAt is not null || _dragging || _ending is null) return;
            Finish();
        });
        _away.Poke();
    }

    /// The ending is over: on to the next one running, or the card goes.
    void Finish()
    {
        _ending = null;
        Draggable(false);
        if (_item is not null) _item.PropertyChanged -= OnItemChanged;
        _item = null;
        var next = _downloads?.Items.FirstOrDefault(i => i.IsRunning);
        if (next is null)
        {
            _ = Motion.Close(this, e => Motion.SlideOut(e, 0, 6, Motion.Exit));
            return;
        }
        Show(next);
        _ = Motion.FadeUp(Body, 0, 4, 260);
    }

    // ------------------------------------------------------------ dragging the file out

    /// The finished file, dragged out of the card: another app gets the file
    /// itself (Discord or a chat attaches it, a folder copies it). The drag is
    /// started here rather than by WinUI (CanDrag): most of the card is a button,
    /// which keeps a press to itself, and WinUI's own watch for a drag then holds
    /// back the pointer's moves without ever starting one.
    void Draggable(bool can)
    {
        _canDrag = can;
        if (!can) _pressedAt = null;
    }

    void OnCardPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(Card);
        _pressedAt = _canDrag && point.Properties.IsLeftButtonPressed && !OnButton(e.OriginalSource as DependencyObject)
            ? point.Position : null;
        // Off the body (the icon), nothing holds the pointer: the card does, till it moves off.
        if (_pressedAt is not null && !Body.PointerCaptures.Any()) Card.CapturePointer(e.Pointer);
    }

    /// On the cancel or the folder button: those stay buttons.
    bool OnButton(DependencyObject? at)
    {
        for (; at is not null && at != Card; at = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(at))
            if (at == CancelButton || at == ActionButton) return true;
        return false;
    }

    async void OnCardMoved(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (_pressedAt is not { } from || !_canDrag) return;
        var point = e.GetCurrentPoint(Card);
        double dx = point.Position.X - from.X, dy = point.Position.Y - from.Y;
        if (dx * dx + dy * dy < DragAfter * DragAfter) return;
        _pressedAt = null;
        // Let go of the pointer, so the body neither stays pressed nor clicks at the drop.
        Body.ReleasePointerCaptures();
        Card.ReleasePointerCaptures();
        try { await Card.StartDragAsync(point); }
        catch (Exception) { _dragging = false; }  // a drag that can't start never takes Dungaw down
    }

    void OnCardLetGo()
    {
        _pressedAt = null;
        Card.ReleasePointerCaptures();
    }

    async void OnDragStarting(UIElement sender, DragStartingEventArgs e)
    {
        if (_ending != DownloadState.Completed || _item is not { } item) { e.Cancel = true; return; }
        // The card itself goes along under the pointer, as WinUI draws a drag.
        e.AllowedOperations = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy;
        _dragging = true;
        var wait = e.GetDeferral();
        try
        {
            if (!await Downloads.OfferFileAsync(item, e.Data)) { e.Cancel = true; _dragging = false; }
        }
        catch (Exception) { e.Cancel = true; _dragging = false; }  // a drag that can't start never takes Dungaw down
        finally { wait.Complete(); }
    }

    void OnDropCompleted(UIElement sender, DropCompletedEventArgs e)
    {
        _dragging = false;
        // Handed over (or let go elsewhere): the card goes as it would have.
        if (_ending is not null && !_over) Away(TimeSpan.FromSeconds(1.5));
    }

    // ------------------------------------------------------------ clicks

    void OnBodyClick(object sender, RoutedEventArgs e)
    {
        if (_ending == DownloadState.Completed && _item is { } done)
        {
            Downloads.Open(done);
            Finish();
            return;
        }
        ListRequested?.Invoke();
    }

    void OnActionClick(object sender, RoutedEventArgs e)
    {
        if (_item is not { } item || _downloads is null) return;
        switch (_ending)
        {
            case DownloadState.Completed:
                Downloads.ShowInFolder(item);
                Finish();
                break;
            case DownloadState.Interrupted:
                _ending = null;
                if (!_downloads.TryResume(item)) { Finish(); RestartRequested?.Invoke(item); return; }
                Rest();
                Render();
                break;
            default:
                _downloads.TogglePause(item);
                Render();
                break;
        }
    }

    void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if (_item is { } item) _downloads?.Cancel(item);
    }
}
