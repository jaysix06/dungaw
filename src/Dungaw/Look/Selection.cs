using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace Dungaw.Look;

/// The row you're on reads in semibold (on its soft fill, Design.xaml): the tab
/// in front, a setting's section, the result Ctrl+K or history is on. No bar
/// beside it.
public static class Selection
{
    /// Keeps a list's selected row in semibold from now on.
    public static void BoldSelected(ListViewBase list)
    {
        list.SelectionChanged += (_, _) => Refresh(list);
        list.ContainerContentChanging += (_, a) =>
        {
            if (!a.InRecycleQueue && a.ItemContainer is SelectorItem item) Mark(item, item.IsSelected);
        };
        list.Loaded += (_, _) => Refresh(list);
        // Rows written in markup (Settings' sections) only exist once the list is first laid out.
        list.SizeChanged += (_, _) => Refresh(list);
    }

    public static void Refresh(ListViewBase list)
    {
        for (int i = 0; i < list.Items.Count; i++)
            if (list.ContainerFromIndex(i) is SelectorItem item) Mark(item, item.IsSelected);
    }

    /// The row's title (the TextBlock tagged "title", else its first text) in semibold or not.
    public static void Mark(SelectorItem item, bool on)
    {
        var root = item.ContentTemplateRoot ?? item.Content as DependencyObject;
        if (root is null) return;
        if ((Find(root, t => t.Tag is "title") ?? Find(root, _ => true)) is { } title)
            title.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
    }

    /// Like VisualTree.FindChild, but it looks inside panels not drawn yet and skips icons.
    static TextBlock? Find(DependencyObject root, Func<TextBlock, bool> match)
    {
        if (root is TextBlock t && match(t)) return t;
        // An icon draws its glyph with a TextBlock of its own: not the row's title.
        if (root is IconElement) return null;
        int count = VisualTreeHelper.GetChildrenCount(root);
        if (count == 0 && root is Panel panel)
        {
            // Not drawn yet: its children are there, just not in the visual tree.
            foreach (var child in panel.Children)
                if (Find(child, match) is { } found) return found;
            return null;
        }
        for (int i = 0; i < count; i++)
            if (Find(VisualTreeHelper.GetChild(root, i), match) is { } found) return found;
        return null;
    }
}
