using Microsoft.UI.Input;
using Microsoft.UI.Xaml;

namespace Dungaw.Look;

/// The pointer's shape over an element. ProtectedCursor is only open to a
/// control's own subclass, so it's set from outside by reflection.
public static class Cursors
{
    static readonly System.Reflection.PropertyInfo? Protected = typeof(UIElement).GetProperty("ProtectedCursor",
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

    /// The shape over element, or the usual arrow for null.
    public static void Set(UIElement element, InputSystemCursorShape? shape) =>
        Protected?.SetValue(element, shape is { } s ? InputSystemCursor.Create(s) : null);
}
