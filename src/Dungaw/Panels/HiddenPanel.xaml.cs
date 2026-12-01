using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Dungaw.Store;

namespace Dungaw;

/// What's hidden on the current site (Ctrl+Shift+U).
public sealed partial class HiddenPanel : UserControl
{
    HiddenElements? _hidden;
    string _host = "";

    public event Action? Unhidden;
    public event Action? HideMoreRequested;
    public event Action? Dismissed;

    public HiddenPanel()
    {
        InitializeComponent();
    }

    public void Open(HiddenElements hidden, string host)
    {
        _hidden = hidden;
        _host = host;
        Heading.Text = "Hidden on " + HiddenElements.Key(host);
        Refresh();
        Visibility = Visibility.Visible;
        DispatcherQueue.TryEnqueue(() => Focus(FocusState.Programmatic));
    }

    void Refresh()
    {
        var entries = _hidden?.For(_host).ToList() ?? [];
        Items.ItemsSource = entries;
        var hide = KeyHints.Of("hide");
        PanelKeys.ShowEmpty(Items, EmptyText, entries.Count == 0, "Nothing is hidden on this site." +
            (hide.Length > 0 ? $" Press {hide}, then click what you'd rather not see." : ""));
    }

    void OnUnhideClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not HiddenEntry entry || _hidden is null) return;
        _hidden.Remove(_host, entry.Selector);
        Refresh();
        Unhidden?.Invoke();
    }

    void OnHideMoreClick(object sender, RoutedEventArgs e) => HideMoreRequested?.Invoke();
    void OnDoneClick(object sender, RoutedEventArgs e) => Dismissed?.Invoke();

    void OnKeyDown(object sender, KeyRoutedEventArgs e) => PanelKeys.Handle(e, Items, () => Dismissed?.Invoke());
}
