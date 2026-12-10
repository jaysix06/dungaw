using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Dungaw.Look;

/// A few choices in one field: a space's lock, a tab's sound, how far back to
/// clear history.
public static class Segmented
{
    /// Choices side by side in one field, the chosen one on a soft fill that
    /// glides from one to the next.
    public static Grid Make(string[] labels, int selected, Action<int> picked)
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
                Style = (Style)Application.Current.Resources["QuietTextButton"], Content = text, Height = double.NaN,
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
