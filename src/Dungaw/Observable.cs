using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Dungaw;

/// Something the window binds to (a tab, a space, a download): it says when a
/// property changes, so what shows it follows.
public abstract partial class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    /// Sets the field and says so, if the value is new; true if it was.
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }

    /// Says these properties changed (ones worked out from others).
    protected internal void Notify(params string[] names)
    {
        foreach (var n in names) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    }
}
