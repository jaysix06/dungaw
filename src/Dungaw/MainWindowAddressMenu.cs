using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Dungaw.Address;
using Dungaw.Look;
using Windows.ApplicationModel.DataTransfer;

namespace Dungaw;

/// The address field's right-click menu: the usual editing commands, and Paste
/// and go. Dungaw's own, because the text box's built-in one takes the keyboard
/// as it opens, and the field, thinking it was left, put the site back in place
/// of the address (and moved itself), which closed the menu straight away.
public sealed partial class MainWindow
{
    MenuFlyout? _addressMenu;
    MenuFlyoutItem? _pasteGoItem;

    /// True while the menu is open: the field losing the keyboard to it isn't you leaving.
    bool _addressMenuOpen;
    /// The menu gave the keyboard back to the field: no selecting all of it again.
    bool _addressMenuReturning;
    /// A command from the menu sent you elsewhere (Paste and go): the field is left for real.
    bool _addressMenuLeaving;

    void SetUpAddressMenu()
    {
        // The box inside is made with the field's template, and again each time the
        // field moves to another place.
        AddressBox.Loaded += (_, _) =>
        {
            if (VisualTree.FindChild<TextBox>(AddressBox) is { } inner) inner.ContextFlyout = AddressMenu(inner);
        };
    }

    MenuFlyout AddressMenu(TextBox box)
    {
        if (_addressMenu is not null) return _addressMenu;
        var menu = GlassLook.Dress(new MenuFlyout());
        MenuFlyoutItem Item(string text, string glyph, string? keys, Action click)
        {
            var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
            if (keys is not null) item.KeyboardAcceleratorTextOverride = keys;
            item.Click += (_, _) => click();
            menu.Items.Add(item);
            return item;
        }
        TextBox Box() => VisualTree.FindChild<TextBox>(AddressBox) ?? box;

        var undo = Item("Undo", "", "Ctrl+Z", () => Box().Undo());
        menu.Items.Add(new MenuFlyoutSeparator());
        var cut = Item("Cut", "", "Ctrl+X", () => Box().CutSelectionToClipboard());
        var copy = Item("Copy", "", "Ctrl+C", () => Box().CopySelectionToClipboard());
        var paste = Item("Paste", "", "Ctrl+V", () => Box().PasteFromClipboard());
        _pasteGoItem = Item("Paste and go", "", null, () =>
        {
            _addressMenuLeaving = true;
            Run(PasteAndGo());
        });
        var delete = Item("Delete", "", null, () =>
        {
            var b = Box();
            if (b.SelectionLength > 0) b.SelectedText = "";
        });
        menu.Items.Add(new MenuFlyoutSeparator());
        var selectAll = Item("Select all", "", "Ctrl+A", () => Box().SelectAll());

        menu.Opening += async (_, _) =>
        {
            _addressMenuOpen = true;
            _addressMenuLeaving = false;
            var b = Box();
            bool selected = b.SelectionLength > 0;
            undo.IsEnabled = b.CanUndo;
            cut.IsEnabled = copy.IsEnabled = delete.IsEnabled = selected;
            selectAll.IsEnabled = b.Text.Length > 0 && b.SelectionLength < b.Text.Length;
            // What's on the clipboard decides whether pasting can go anywhere, and where.
            var content = Clipboard.GetContent();
            bool hasText = content.Contains(StandardDataFormats.Text);
            paste.IsEnabled = _pasteGoItem!.IsEnabled = hasText;
            _pasteGoItem.Text = "Paste and go";
            if (!hasText) return;
            try
            {
                var text = (await content.GetTextAsync()).Trim();
                bool any = text.Length > 0;
                paste.IsEnabled = _pasteGoItem.IsEnabled = any;
                _pasteGoItem.Text = any && Omnibox.AsAddress(text) is null ? "Paste and search" : "Paste and go";
            }
            catch (Exception) { /* the clipboard is busy: the items stay as they are */ }
        };
        menu.Closed += (_, _) =>
        {
            _addressMenuOpen = false;
            if (_addressMenuLeaving)
            {
                // Gone to the page: what leaving the field would have done.
                _addressMenuLeaving = false;
                StyleAddressField();
                if (!AddressHasKeyboard) AddressLeft();
                return;
            }
            // Back to the field, the caret or selection where the command left it,
            // unless the click that closed the menu went somewhere else.
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_addressMenuOpen || AddressHasKeyboard) return;
                if (FocusedElement() is null or MenuFlyoutItem or MenuFlyoutPresenter)
                {
                    _addressMenuReturning = true;
                    Box().Focus(FocusState.Programmatic);
                }
                else
                {
                    StyleAddressField();
                    AddressLeft();
                }
            });
        };
        return _addressMenu = menu;
    }
}
