using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Dungaw;

/// The keys every list panel answers the same way: Esc closes it; in its search
/// box, Down goes to the list and Enter opens the first row; on a row, Enter
/// opens it and Delete removes it.
static class PanelKeys
{
    public static void Handle(KeyRoutedEventArgs e, ListView list, Action close,
        Action<object>? open = null, Action<object>? remove = null)
    {
        bool inBox = e.OriginalSource is TextBox;
        switch (e.Key)
        {
            case VirtualKey.Escape:
                close();
                break;
            case VirtualKey.Down when inBox && list.Items.Count > 0:
                list.SelectedIndex = 0;
                (list.ContainerFromIndex(0) as ListViewItem)?.Focus(FocusState.Keyboard);
                break;
            case VirtualKey.Enter when open is not null && inBox && list.Items.Count > 0:
                open(list.Items[0]);
                break;
            case VirtualKey.Enter when open is not null && !inBox && list.SelectedItem is { } row:
                open(row);
                break;
            case VirtualKey.Delete when remove is not null && !inBox && list.SelectedItem is { } row:
                remove(row);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    /// The list, or what it says when there is nothing in it.
    public static void ShowEmpty(ListView list, TextBlock empty, bool isEmpty, string text)
    {
        empty.Text = text;
        empty.Visibility = isEmpty ? Visibility.Visible : Visibility.Collapsed;
        list.Visibility = isEmpty ? Visibility.Collapsed : Visibility.Visible;
    }
}
