using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Dungaw.Look;
using Dungaw.Store;
using Dungaw.Tabs;
using Windows.UI;

namespace Dungaw;

/// The flyout that makes a space (+ in the column) or changes one (right-click):
/// its name, icon and colour; for a new one, whether it has its own sign-ins and
/// whether it's private; and whether it's locked with a PIN or a password.
/// Nothing changes until Create space (or Save); Esc or a click away leaves it.
public sealed partial class MainWindow
{
    void NewSpace() => ShowSpaceForm(null, NewSpaceButton);

    void EditSpace(Space space, FrameworkElement? anchor)
    {
        if (space.IsLocked) return;
        ShowSpaceForm(space, anchor ?? SpacesStrip);
    }

    /// The space whose sign-ins a new space shares when it doesn't get its own:
    /// the one in front, or from a private space the first everyday one.
    Space? SharingFrom() => !_space.Private ? _space : _spaces.FirstOrDefault(s => !s.Private);

    static readonly string[] LockKinds = ["", SpaceLock.Pin, SpaceLock.Password];

    void ShowSpaceForm(Space? editing, FrameworkElement anchor)
    {
        bool making = editing is null;
        int n = _spaces.Count;
        string icon = editing?.Icon ?? SpaceLook.Icons[n % SpaceLook.Icons.Length];
        string accent = editing?.Accent ?? SpaceLook.Accents[n % SpaceLook.Accents.Length];
        string kind = editing?.Lock?.Kind ?? "";
        var from = SharingFrom();

        // ---- its look: a tile that shows it as it will be, and its name
        var tileIcon = new FontIcon { Glyph = icon, FontSize = 20 };
        var tile = new Border
        {
            Width = 46, Height = 46, CornerRadius = new CornerRadius(15), Child = tileIcon,
            BorderThickness = new Thickness(1), BorderBrush = Palette.Brush("PanelBorderBrush"),
        };
        var name = new TextBox
        {
            Text = editing?.Name ?? "Space " + (n + 1), PlaceholderText = "Name",
            VerticalAlignment = VerticalAlignment.Center,
        };
        var heading = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        heading.Children.Add(new TextBlock { Text = making ? "New space" : "Space", Style = StyleOf("PanelTitle") });
        heading.Children.Add(new TextBlock { Text = making ? "A set of tabs of its own" : About(editing!), Style = StyleOf("CaptionText") });
        var top = new Grid { ColumnSpacing = 12 };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition());
        top.Children.Add(tile);
        Grid.SetColumn(heading, 1);
        top.Children.Add(heading);

        // ---- icon and colour
        var icons = new Grid { ColumnSpacing = 2, RowSpacing = 2 };
        for (int c = 0; c < 6; c++) icons.ColumnDefinitions.Add(new ColumnDefinition());
        icons.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        icons.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var iconButtons = new List<Button>();
        var rings = new List<(Border Ring, string Hex)>();
        for (int i = 0; i < SpaceLook.Icons.Length; i++)
        {
            var glyph = SpaceLook.Icons[i];
            var b = new Button { Style = StyleOf("QuietButton"), Width = 38, Height = 34, Content = glyph, FontSize = 15,
                HorizontalAlignment = HorizontalAlignment.Center };
            Grid.SetColumn(b, i % 6);
            Grid.SetRow(b, i / 6);
            b.Click += (_, _) => { icon = glyph; Paint(); _ = Motion.Pop(tileIcon, 0, 0.6f); };
            iconButtons.Add(b);
            icons.Children.Add(b);
        }
        var colours = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var hex in SpaceLook.Accents)
        {
            var ring = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), BorderThickness = new Thickness(2),
                Padding = new Thickness(3) };
            var swatch = new Button
            {
                Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Padding = new Thickness(0),
                Background = new SolidColorBrush(Palette.Parse(hex)), BorderThickness = new Thickness(0),
            };
            Motion.Hover(swatch, 1.12f, 0.9f);
            swatch.Click += (_, _) => { accent = hex; Paint(); _ = Motion.Pop(ring, 0, 0.8f); };
            ring.Child = swatch;
            rings.Add((ring, hex));
            colours.Children.Add(ring);
        }

        void Paint()
        {
            var c = Palette.Parse(accent);
            var accentBrush = new SolidColorBrush(c);
            tileIcon.Glyph = icon;
            tileIcon.Foreground = accentBrush;
            tile.Background = new SolidColorBrush(Color.FromArgb(0x24, c.R, c.G, c.B));
            foreach (var b in iconButtons)
            {
                bool on = (string)b.Content == icon;
                b.Background = on ? Palette.Brush("ListViewItemBackgroundSelected") : Palette.Transparent;
                b.Foreground = on ? accentBrush : Palette.Brush("IconBrush");
            }
            foreach (var (ring, hex) in rings)
                ring.BorderBrush = hex == accent ? Palette.Brush("SelectedRingBrush") : Palette.Transparent;
        }
        Paint();

        // ---- sign-ins and private (new spaces only: a profile isn't swapped later)
        var own = OptionRow("", "Its own sign-ins", "");
        var priv = OptionRow("", "Private", "Its tabs are private and stay out of history. They end when Dungaw closes.");
        void Note()
        {
            own.Note.Text = own.Toggle.IsOn || from is null
                ? "Starts signed out of every site, kept apart from your other spaces."
                : $"Off: shares sign-ins with {from.Name}.";
        }
        Note();
        own.Toggle.Toggled += (_, _) => Note();
        priv.Toggle.Toggled += (_, _) => Motion.Toggle(own.Row, !priv.Toggle.IsOn, e => Motion.FadeUp(e, 0, -6, 260), 120);

        // ---- the lock
        var lockRow = OptionRow("", "Lock", "Ask for a PIN or password before its tabs are shown.", withToggle: false);
        var secret = new PasswordBox { PasswordRevealMode = PasswordRevealMode.Peek };
        var again = new PasswordBox { PasswordRevealMode = PasswordRevealMode.Peek };
        var keepNote = new TextBlock { Style = StyleOf("CaptionText"), Visibility = Visibility.Collapsed };
        var problem = new TextBlock { FontSize = 12, Foreground = Palette.Brush("DangerTextBrush"), Visibility = Visibility.Collapsed };
        var secretPanel = new StackPanel { Spacing = 6, Visibility = kind == "" ? Visibility.Collapsed : Visibility.Visible,
            Children = { secret, again, keepNote, problem } };
        void Entry()
        {
            bool pin = kind == SpaceLock.Pin;
            secret.PlaceholderText = pin ? $"PIN ({SpaceLock.ShortestPin} to {SpaceLock.LongestPin} digits)" : "Password";
            again.PlaceholderText = pin ? "The PIN again" : "The password again";
            foreach (var box in new[] { secret, again })
            {
                box.MaxLength = pin ? SpaceLock.LongestPin : 0;
                box.InputScope = Scope(pin ? Microsoft.UI.Xaml.Input.InputScopeNameValue.NumericPin : Microsoft.UI.Xaml.Input.InputScopeNameValue.Password);
            }
            bool keeps = editing?.Lock?.Kind == kind;
            keepNote.Text = pin ? "Leave both empty to keep the PIN it has." : "Leave both empty to keep the password it has.";
            keepNote.Visibility = keeps ? Visibility.Visible : Visibility.Collapsed;
            problem.Visibility = Visibility.Collapsed;
        }
        Entry();
        var segments = Segmented(["None", "PIN", "Password"], Array.IndexOf(LockKinds, kind), i =>
        {
            bool had = kind != "";
            kind = LockKinds[i];
            secret.Password = again.Password = "";
            Entry();
            Motion.Toggle(secretPanel, kind != "", e => Motion.FadeUp(e, 0, -6, 260), 120);
            if (kind != "") DispatcherQueue.TryEnqueue(() => secret.Focus(FocusState.Programmatic));
            else if (had) problem.Visibility = Visibility.Collapsed;
        });
        var lockSection = new StackPanel { Spacing = 10, Children = { lockRow.Row, segments, secretPanel } };

        // ---- create or save
        var commit = new Button
        {
            Content = making ? "Create space" : "Save", Style = StyleOf("AccentButtonStyle"),
            HorizontalAlignment = HorizontalAlignment.Stretch, Height = 36,
            CornerRadius = (CornerRadius)Application.Current.Resources["CardCorner"],
        };

        var options = new StackPanel { Spacing = 4 };
        if (making) { options.Children.Add(own.Row); options.Children.Add(priv.Row); }

        var sections = new List<UIElement>
        {
            top, name,
            Labelled("Icon", icons), Labelled("Colour", colours),
            Rule(),
        };
        if (making) sections.Add(options);
        sections.Add(lockSection);
        sections.Add(commit);
        var panel = new StackPanel { Width = 320, Spacing = 14, Padding = new Thickness(4, 6, 4, 4) };
        foreach (var s in sections) panel.Children.Add(s);

        var flyout = GlassLook.Dress(new Flyout { Content = panel });
        // Up from + at the foot of the column.
        if (making) flyout.Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.TopEdgeAlignedLeft;

        async void Commit()
        {
            var title = name.Text.Trim();
            if (title.Length == 0) { Motion.Shake(name); name.Focus(FocusState.Programmatic); return; }
            SpaceLock? newLock = editing?.Lock;
            if (kind == "") newLock = null;
            else if (!(editing?.Lock?.Kind == kind && secret.Password.Length == 0 && again.Password.Length == 0))
            {
                if (SpaceLock.Problem(kind, secret.Password, again.Password) is { } wrong)
                {
                    problem.Text = wrong;
                    if (problem.Visibility != Visibility.Visible) _ = Motion.Open(problem, e => Motion.FadeIn(e, 180));
                    Motion.Shake(secretPanel);
                    var fix = SpaceLock.Problem(kind, secret.Password, secret.Password) is null ? again : secret;
                    fix.Focus(FocusState.Programmatic);
                    return;
                }
                commit.IsEnabled = false;
                var typed = secret.Password;
                newLock = await Task.Run(() => SpaceLock.Make(kind, typed));
            }
            flyout.Hide();

            if (editing is not null)
            {
                editing.Name = title;
                editing.Icon = icon;
                editing.Accent = accent;
                // You're in it: it stays open until Lock now, or until Dungaw closes.
                if (newLock is not null && editing.Lock is null) editing.Unlocked = true;
                editing.Lock = newLock;
                UpdateSpaceName();
                ApplyBackdrop();
                _state.SessionChanged();
                return;
            }

            var id = Guid.NewGuid().ToString("N")[..8];
            bool isPrivate = priv.Toggle.IsOn;
            var space = new Space
            {
                Id = id, Name = title, Icon = icon, Accent = accent, Private = isPrivate,
                Profile = isPrivate ? SavedSpace.PrivateProfileFor(id)
                    : own.Toggle.IsOn || from is null ? SavedSpace.ProfileFor(id)
                    : from.Profile,
                Lock = newLock, Unlocked = true,
            };
            _spaces.Add(space);
            SwitchSpace(space);
            _state.SessionChanged();
        }

        commit.Click += (_, _) => Commit();
        name.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; Commit(); } };
        foreach (var box in new[] { secret, again })
        {
            box.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; Commit(); } };
            box.PasswordChanged += (_, _) =>
            {
                if (problem.Visibility == Visibility.Visible) _ = Motion.Close(problem, e => Motion.FadeOut(e, 120));
            };
        }

        flyout.Opened += (_, _) =>
        {
            Motion.Stagger(panel.Children, 0, 30, 10, 380);
            _ = Motion.Pop(tile, 40, 0.7f);
            name.Focus(FocusState.Programmatic);
            name.SelectAll();
        };
        flyout.ShowAt(anchor);
    }

    /// In a line, what kind of space it is: private, its own sign-ins, or shared with whom.
    string About(Space space)
    {
        if (space.Private) return "Private: its tabs and sign-ins end with Dungaw";
        var others = _spaces.Where(s => s != space && s.Profile == space.Profile).Select(s => s.Name).ToList();
        return others.Count == 0 ? "Its own sign-ins" : "Shares sign-ins with " + string.Join(", ", others);
    }

    static Style StyleOf(string key) => (Style)Application.Current.Resources[key];

    static Microsoft.UI.Xaml.Input.InputScope Scope(Microsoft.UI.Xaml.Input.InputScopeNameValue value) =>
        new() { Names = { new Microsoft.UI.Xaml.Input.InputScopeName(value) } };

    /// A small heading above a part of the form.
    static StackPanel Labelled(string label, UIElement content) => new()
    {
        Spacing = 6,
        Children = { new TextBlock { Text = label, Style = StyleOf("CaptionText"), Margin = new Thickness(2, 0, 0, 0) }, content },
    };

    static Border Rule() => new() { Height = 1, Background = Palette.Brush("SettingCardLineBrush"), Margin = new Thickness(0, 2, 0, 2) };

    /// One choice, as in Settings: an icon, its name, a line about it, and a switch
    /// that flips from anywhere on the row.
    static (Grid Row, ToggleSwitch Toggle, TextBlock Note) OptionRow(string glyph, string header, string note, bool withToggle = true)
    {
        var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(2, 4, 2, 4), Background = Palette.Transparent };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var box = new Border
        {
            Width = 32, Height = 32, CornerRadius = (CornerRadius)Application.Current.Resources["CardCorner"],
            Background = Palette.Brush("SettingCardBrush"), VerticalAlignment = VerticalAlignment.Top,
            Child = new FontIcon { Glyph = glyph, FontSize = 14, Foreground = Palette.Brush("IconBrush") },
        };
        var words = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        var noteText = new TextBlock { Text = note, Style = StyleOf("CardNote") };
        words.Children.Add(new TextBlock { Text = header, Style = StyleOf("CardTitle"), FontSize = 13 });
        words.Children.Add(noteText);
        Grid.SetColumn(words, 1);
        row.Children.Add(box);
        row.Children.Add(words);
        var toggle = new ToggleSwitch { OnContent = "", OffContent = "", MinWidth = 0, Margin = new Thickness(0, 0, -12, 0),
            VerticalAlignment = VerticalAlignment.Center };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(toggle, header);
        if (withToggle)
        {
            Grid.SetColumn(toggle, 2);
            row.Children.Add(toggle);
            row.Tapped += (_, e) =>
            {
                if (e.OriginalSource is DependencyObject d && IsInside(d, toggle)) return;
                toggle.IsOn = !toggle.IsOn;
            };
        }
        return (row, toggle, noteText);
    }

    static bool IsInside(DependencyObject d, DependencyObject container)
    {
        for (var at = d; at is not null; at = VisualTreeHelper.GetParent(at))
            if (at == container) return true;
        return false;
    }

    /// Choices side by side in one field, the chosen one on a soft fill that
    /// glides from one to the next.
    static Grid Segmented(string[] labels, int selected, Action<int> picked)
    {
        var host = new Grid
        {
            Height = 34, Padding = new Thickness(3), BorderThickness = new Thickness(1),
            CornerRadius = (CornerRadius)Application.Current.Resources["CardCorner"],
            Background = Palette.Brush("FieldBrush"), BorderBrush = Palette.Brush("FieldEdgeBrush"),
        };
        foreach (var _ in labels) host.ColumnDefinitions.Add(new ColumnDefinition());
        var thumb = new Border
        {
            CornerRadius = (CornerRadius)Application.Current.Resources["ControlCorner"],
            Background = Palette.Brush("ListViewItemBackgroundSelected"),
        };
        host.Children.Add(thumb);
        var words = new List<TextBlock>();
        int at = Math.Max(0, selected);
        void Show(bool animate)
        {
            var to = new Vector3((float)(at * thumb.ActualWidth), 0, 0);
            if (animate && Motion.On) Motion.MoveTo(thumb, to, 320); else Motion.Place(thumb, to);
            for (int i = 0; i < words.Count; i++)
            {
                words[i].FontWeight = i == at ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
                words[i].Foreground = Palette.Brush(i == at ? "TextBrush" : "MutedTextBrush");
            }
        }
        for (int i = 0; i < labels.Length; i++)
        {
            int index = i;
            var text = new TextBlock { Text = labels[i], FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center };
            words.Add(text);
            var button = new Button
            {
                Style = StyleOf("QuietTextButton"), Content = text, Height = double.NaN,
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                Background = Palette.Transparent,
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, labels[i]);
            button.Click += (_, _) =>
            {
                if (index == at) return;
                at = index;
                Show(animate: true);
                picked(index);
            };
            Grid.SetColumn(button, i);
            host.Children.Add(button);
        }
        thumb.SizeChanged += (_, _) => Show(animate: false);
        Show(animate: false);
        return host;
    }
}
