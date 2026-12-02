using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Dungaw.Look;

/// Buttons that belong to a row (remove, show in folder) stay out of the way until
/// the pointer is on the row or the keyboard is in it, then fade in.
public static class HoverReveal
{
    sealed class State
    {
        public List<UIElement> Targets = [];
        public bool Over, Focused;
    }

    static readonly ConditionalWeakTable<UIElement, State> Rows = new();

    /// Fades targets in while row is under the pointer or holds the keyboard. Safe to
    /// call again for a recycled row: the targets are replaced and hidden.
    public static void Attach(UIElement row, params UIElement[] targets)
    {
        if (!Rows.TryGetValue(row, out var state))
        {
            state = new State();
            Rows.Add(row, state);
            row.PointerEntered += (_, _) => { state.Over = true; Show(state); };
            row.PointerExited += (_, _) => { state.Over = false; Show(state); };
            row.PointerCanceled += (_, _) => { state.Over = false; Show(state); };
            row.GotFocus += (_, _) => { state.Focused = true; Show(state); };
            row.LostFocus += (_, _) => row.DispatcherQueue.TryEnqueue(() =>
            {
                state.Focused = row.XamlRoot is { } root && FocusManager.GetFocusedElement(root) is DependencyObject focused
                    && IsInside(focused, row);
                Show(state);
            });
        }
        state.Targets = targets.ToList();
        state.Over = state.Focused = false;
        foreach (var t in state.Targets) Motion.FadeTo(t, 0, 1);
    }

    static void Show(State state)
    {
        bool on = state.Over || state.Focused;
        foreach (var t in state.Targets) Motion.FadeTo(t, on ? 1 : 0, on ? 160 : 120);
    }

    static bool IsInside(DependencyObject element, UIElement row)
    {
        for (var e = element; e is not null; e = VisualTreeHelper.GetParent(e))
            if (e == row) return true;
        return false;
    }

    /// The element in a row's template tagged tag (a button), or null.
    public static T? Find<T>(DependencyObject root, string tag) where T : FrameworkElement
    {
        if (root is T t && Equals(t.Tag, tag)) return t;
        int count = VisualTreeHelper.GetChildrenCount(root);
        if (count == 0 && root is Panel panel)
        {
            foreach (var child in panel.Children)
                if (Find<T>(child, tag) is { } found) return found;
            return null;
        }
        for (int i = 0; i < count; i++)
            if (Find<T>(VisualTreeHelper.GetChild(root, i), tag) is { } found) return found;
        return null;
    }
}
