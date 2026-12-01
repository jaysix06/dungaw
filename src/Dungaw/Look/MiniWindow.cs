using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Dungaw.Look;

/// A window in a few strokes (its frame, a column of tabs and a page), light or
/// dark: the theme choices in the welcome and in Settings.
public static class MiniWindow
{
    static Style S(string key) => (Style)Application.Current.Resources[key];

    public static Grid Draw(bool dark)
    {
        string mode = dark ? "Dark" : "Light";
        var g = new Grid();
        g.Children.Add(new Border { Style = S("MiniFrame" + mode) });
        var tabs = new StackPanel { Spacing = 6, Margin = new Thickness(10, 16, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        foreach (var w in new[] { 34, 26, 30, 22 })
            tabs.Children.Add(new Border { Style = S("MiniLine" + mode), Height = 4, Width = w, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left });
        g.Children.Add(tabs);
        var lines = new StackPanel { Spacing = 6, Margin = new Thickness(12, 14, 12, 0) };
        foreach (var w in new[] { 60, 90, 76 })
            lines.Children.Add(new Border { Style = S("MiniLine" + mode), Height = 4, Width = w, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left });
        g.Children.Add(new Border { Style = S("MiniPage" + mode), Margin = new Thickness(54, 10, 8, 8), CornerRadius = new CornerRadius(5), Child = lines });
        return g;
    }

    /// One theme's picture, width × height: "Same as Windows" is half light, half dark.
    public static Grid ForTheme(Store.Theme theme, double width, double height)
    {
        var mini = new Grid { Width = width, Height = height, CornerRadius = new CornerRadius(8) };
        if (theme == Store.Theme.System)
        {
            var light = Draw(false);
            var dark = Draw(true);
            light.Clip = new RectangleGeometry { Rect = new(0, 0, width / 2, height) };
            dark.Clip = new RectangleGeometry { Rect = new(width / 2, 0, width / 2, height) };
            mini.Children.Add(light);
            mini.Children.Add(dark);
        }
        else mini.Children.Add(Draw(theme == Store.Theme.Dark));
        return mini;
    }
}
