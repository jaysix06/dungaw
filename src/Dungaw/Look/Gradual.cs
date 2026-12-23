using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Dungaw.Look;

/// A long column of cards, the first time it's shown: what fits on screen at once, and
/// the rest a few to a frame just after, below the fold. All at once, WinUI makes every
/// card before it draws the next frame, and the window stands still meanwhile.
static class Gradual
{
    /// More than fit in the window's tallest panel.
    const int First = 12;
    const int EachFrame = 3;

    /// The children still to come, in order; empty once they're all in.
    static readonly ConditionalWeakTable<Panel, Queue<UIElement>> Waiting = new();

    /// Call it as panel is about to show. Only the first time does anything.
    public static void Show(Panel panel)
    {
        if (Waiting.TryGetValue(panel, out _)) return;
        var rest = new Queue<UIElement>(panel.Children.Skip(First));
        Waiting.Add(panel, rest);
        if (rest.Count == 0) return;
        while (panel.Children.Count > First) panel.Children.RemoveAt(panel.Children.Count - 1);
        void Next(object? sender, object e)
        {
            for (int i = 0; i < EachFrame && rest.Count > 0; i++) panel.Children.Add(rest.Dequeue());
            if (rest.Count == 0) CompositionTarget.Rendering -= Next;
        }
        CompositionTarget.Rendering += Next;
    }

    /// The latest list each panel was given.
    static readonly ConditionalWeakTable<Panel, IEnumerator<UIElement>> Filling = new();

    /// In place of what a panel has, a list whose items are only made as they go in: the
    /// first ones now, then one a frame for as long as the panel is on screen.
    public static void Fill(Panel panel, IEnumerable<UIElement> items, int first)
    {
        panel.Children.Clear();
        var next = items.GetEnumerator();
        Filling.AddOrUpdate(panel, next);
        for (int i = 0; i < first; i++)
        {
            if (!next.MoveNext()) return;
            panel.Children.Add(next.Current);
        }
        void Next(object? sender, object e)
        {
            // Given another list meanwhile, or closed.
            bool current = Filling.TryGetValue(panel, out var latest) && latest == next && panel.XamlRoot is not null;
            if (current && next.MoveNext()) panel.Children.Add(next.Current);
            else CompositionTarget.Rendering -= Next;
        }
        CompositionTarget.Rendering += Next;
    }

    /// Stops a list still going in: its panel has closed.
    public static void Stop(Panel panel) => Filling.Remove(panel);

    /// The rest now, for whoever is about to go to one of them.
    public static void Finish(Panel panel)
    {
        if (!Waiting.TryGetValue(panel, out var rest)) return;
        while (rest.Count > 0) panel.Children.Add(rest.Dequeue());
    }

    /// Every child, those still to come too.
    public static IEnumerable<UIElement> ChildrenOf(Panel panel) =>
        Waiting.TryGetValue(panel, out var rest) ? panel.Children.Concat(rest) : panel.Children;
}
