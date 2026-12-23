using System.Globalization;
using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Dungaw.Look;
using Windows.System;

namespace Dungaw;

/// What's new: on the first launch after an update, the versions since the one last
/// seen, each with what was added, changed and made faster. Settings › About shows
/// it again, with the versions before.
public sealed partial class WhatsNewPanel : UserControl
{
    /// Closed; the panel has hidden itself.
    public event Action? Finished;
    /// "All releases": the releases page, in a new tab.
    public event Action? AllReleasesRequested;

    bool _closing;

    public WhatsNewPanel()
    {
        InitializeComponent();

        // The card stands off the window a little.
        var shadow = new ThemeShadow();
        shadow.Receivers.Add(ShadowCatcher);
        Card.Shadow = shadow;
        Card.Translation = new Vector3(0, 0, 48);

        Motion.Hover(DoneButton, 1.04f, 0.97f);
        Motion.Hover(AllReleasesButton, 1.02f, 0.97f);
    }

    /// The notes bundled with the app (ReleaseNotes.json), newest first.
    public static IReadOnlyList<Release> Bundled { get; } = Load();

    static IReadOnlyList<Release> Load()
    {
        using var stream = typeof(WhatsNewPanel).Assembly.GetManifestResourceStream("Dungaw.ReleaseNotes.json");
        if (stream is null) return [];
        using var reader = new StreamReader(stream);
        return ReleaseNotes.Parse(reader.ReadToEnd());
    }

    /// Shows the releases given, newest first. updatedFrom is the version last seen
    /// before this launch (null when it isn't known or the card was asked for).
    public void Open(IReadOnlyList<Release> releases, string? updatedFrom, bool afterUpdate)
    {
        if (releases.Count == 0) return;
        _closing = false;
        var newest = releases[0];

        Eyebrow.Text = afterUpdate ? "UPDATED" : "RELEASE NOTES";
        Heading.Text = $"What's new in {AppInfo.Name} {newest.Version}";
        Lead.Text = LeadFor(releases, updatedFrom, afterUpdate);

        // Every version since the first makes a long list: what shows at once, then the rest.
        Gradual.Fill(Groups, Notes(releases), first: 8);
        Scroller.ChangeView(null, 0, null, disableAnimation: true);

        Visibility = Visibility.Visible;
        Motion.Rest(IconGlow);
        _ = Motion.FadeIn(ShadeFill, 360);
        _ = Motion.Rise(CardHost, 40);
        _ = Motion.Pop(Icon, 160, 0.6f);
        _ = PopGlowAsync();
        var parts = new List<UIElement> { Eyebrow, Heading, Lead };
        parts.AddRange(Groups.Children.Take(8));
        Motion.Stagger(parts, 200, 55, 14, 420);
        _ = Motion.FadeIn(Footer, 360, 420);
        DispatcherQueue.TryEnqueue(() => DoneButton.Focus(FocusState.Programmatic));
    }

    async Task PopGlowAsync()
    {
        await Motion.Pop(IconGlow, 100, 0.5f, 1f, 150);
        if (Visibility == Visibility.Visible && !_closing) Motion.Breathe(IconGlow, 1.08f, 7);
    }

    static string LeadFor(IReadOnlyList<Release> releases, string? from, bool afterUpdate)
    {
        var released = releases[0].Day is { } d ? $"Released {Day(d)}." : "";
        if (!afterUpdate)
            return releases.Count > 1 ? $"{released} Earlier versions follow.".Trim() : released;
        if (from is null) return $"{AppInfo.Name} has been updated. {released}".Trim();
        return releases.Count > 1
            ? $"Updated from {from}, with everything from the {releases.Count} versions since."
            : $"Updated from {from}. {released}".Trim();
    }

    static string Day(DateOnly d) => d.ToString("MMMM d, yyyy", CultureInfo.CurrentCulture);

    /// The list as it's read, each part made only when it's asked for.
    IEnumerable<UIElement> Notes(IReadOnlyList<Release> releases)
    {
        foreach (var release in releases)
        {
            if (releases.Count > 1)
                yield return new TextBlock
                {
                    Style = S("NotesVersion"),
                    Text = release.Day is { } d ? $"{release.Version}  ·  {Day(d)}" : release.Version,
                    Margin = new Thickness(0, release == releases[0] ? 0 : 10, 0, -10),
                };
            if (release.Added.Count > 0) yield return Group("Added", "", release.Added);
            if (release.Changed.Count > 0) yield return Group("Changed", "", release.Changed);
            if (release.Optimized.Count > 0) yield return Group("Optimized", "", release.Optimized);
        }
    }

    /// A heading with its glyph, then a line for each note.
    StackPanel Group(string title, string glyph, IReadOnlyList<string> items)
    {
        var group = new StackPanel { Spacing = 10 };

        var head = Row();
        var tile = new Border { Style = S("NotesGlyphTile") };
        tile.Child = new FontIcon { Glyph = glyph, Style = S("NotesGlyph") };
        head.Children.Add(tile);
        var name = new TextBlock { Text = title, Style = S("NotesGroupTitle") };
        Grid.SetColumn(name, 1);
        head.Children.Add(name);
        group.Children.Add(head);

        foreach (var item in items)
        {
            var line = Row();
            line.Children.Add(new Border { Style = S("NotesBullet") });
            var text = new TextBlock { Text = item, Style = S("NotesItem") };
            Grid.SetColumn(text, 1);
            line.Children.Add(text);
            group.Children.Add(line);
        }
        return group;
    }

    /// The glyph's column, then the text's.
    static Grid Row()
    {
        var row = new Grid { ColumnSpacing = 14 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        return row;
    }

    Style S(string key) => (Style)(Resources.TryGetValue(key, out var own) ? own : Application.Current.Resources[key]);

    public async void Close()
    {
        if (_closing || Visibility != Visibility.Visible) return;
        _closing = true;
        _ = Motion.FadeOut(ShadeFill, 300);
        await Motion.Leave(CardHost, 280);
        Visibility = Visibility.Collapsed;
        Gradual.Stop(Groups);
        Motion.Rest(IconGlow);
        Finished?.Invoke();
    }

    void OnDoneClick(object sender, RoutedEventArgs e) => Close();
    void OnShadeTapped(object sender, TappedRoutedEventArgs e) => Close();

    void OnAllReleasesClick(object sender, RoutedEventArgs e)
    {
        AllReleasesRequested?.Invoke();
        Close();
    }

    void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape) return;
        Close();
        e.Handled = true;
    }
}
