using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Dungaw.Look;
using Dungaw.Updates;

namespace Dungaw;

/// The update banner: a newer version is on its way, is ready (a restart puts it in
/// place), or stopped coming.
public sealed partial class UpdateBanner : UserControl
{
    /// With less room than this its buttons go under its words.
    const double Roomy = 620;

    /// Restart to update.
    public event Action? RestartRequested;
    /// Try again, after a download that stopped.
    public event Action? RetryRequested;
    public event Action? NotesRequested;
    /// Sent away until the next launch.
    public event Action? LaterRequested;

    UpdateNotice _notice;

    public UpdateBanner()
    {
        InitializeComponent();
        Motion.Hover(ActButton, 1.03f, 0.97f);
    }

    /// Which banner, for which version, and how far its download has got (percent).
    public void Say(UpdateNotice notice, string version, int progress)
    {
        bool changed = notice != _notice;
        _notice = notice;
        Bar.Value = progress;
        TitleText.Text = notice switch
        {
            UpdateNotice.Ready => $"{AppInfo.Name} {version} is ready",
            UpdateNotice.Failed => $"Couldn't download {AppInfo.Name} {version}",
            _ => $"{AppInfo.Name} {version} is available",
        };
        NoteText.Text = notice switch
        {
            UpdateNotice.Ready => "Restart to use it. Your tabs come back.",
            UpdateNotice.Failed => "Check your connection and try again.",
            _ => progress > 0 ? $"Downloading, {progress}%" : "Downloading…",
        };
        if (!changed) return;
        bool act = notice is UpdateNotice.Ready or UpdateNotice.Failed;
        Bar.Visibility = act ? Visibility.Collapsed : Visibility.Visible;
        ActButton.Content = notice == UpdateNotice.Failed ? "Try again" : "Restart to update";
        ActButton.Visibility = act ? Visibility.Visible : Visibility.Collapsed;
        if (act) _ = Motion.Pop(ActButton, 80, 0.85f, 0.7f);
        AutomationProperties.SetName(this, $"{TitleText.Text}. {NoteText.Text}");
    }

    /// The page's width, which the banner has to fit in.
    public void Fit(double room)
    {
        MaxWidth = Math.Max(200, room - 24);
        bool under = room < Roomy;
        Grid.SetRow(Buttons, under ? 1 : 0);
        Grid.SetColumn(Buttons, under ? 0 : 2);
        Grid.SetColumnSpan(Buttons, under ? 3 : 1);
        Buttons.HorizontalAlignment = under ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
        Buttons.Margin = new Thickness(0, under ? 8 : 0, 0, 0);
    }

    void OnNotesClick(object sender, RoutedEventArgs e) => NotesRequested?.Invoke();
    void OnLaterClick(object sender, RoutedEventArgs e) => LaterRequested?.Invoke();

    void OnActClick(object sender, RoutedEventArgs e)
    {
        if (_notice == UpdateNotice.Failed) RetryRequested?.Invoke();
        else RestartRequested?.Invoke();
    }
}
