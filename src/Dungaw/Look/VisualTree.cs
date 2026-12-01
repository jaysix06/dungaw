using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Dungaw.Look;

/// Finding things in what's drawn: the text box inside the address bar, a row's
/// title, whether a click landed inside a control.
public static class VisualTree
{
    /// The first element of type T under parent (that matches, if given), depth first.
    public static T? FindChild<T>(DependencyObject parent, Func<T, bool>? match = null) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found && (match is null || match(found))) return found;
            if (FindChild(child, match) is { } deeper) return deeper;
        }
        return null;
    }

    /// Whether element is ancestor or somewhere inside it.
    public static bool IsInside(DependencyObject? element, DependencyObject ancestor)
    {
        for (var e = element; e is not null; e = VisualTreeHelper.GetParent(e))
            if (e == ancestor) return true;
        return false;
    }
}
