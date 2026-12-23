using Dungaw.Look;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Dungaw;

/// For whoever is checking a build: with DUNGAW_DEBUG and DUNGAW_DEBUG_ADDRESS set to
/// where the field is to be (blank, page, command, or all), words are typed into it over
/// and over with its suggestions coming and going, and debug.log says how each went.
/// Use a throwaway profile (DUNGAW_PROFILE).
public sealed partial class MainWindow
{
    internal async void CheckAddress(string where)
    {
        await Task.Delay(2500);
        CloseOverlays();
        string[] words = ["you", "weather today", "exa", "github.com", "face", "a", "zzqxv", "how to cook rice"];
        string[] places = where == "all" ? ["blank", "page", "command"] : [where];
        int opened = 0;
        for (int round = 0; round < 24; round++)
        {
            var place = places[round % places.Length];
            var word = words[round % words.Length];
            if (place == "blank") NewTab();
            else
            {
                if (_tabs.Selected is not { Url.Length: > 0 }) { Run(Go(_tabs.Selected!, "https://example.com/")); await Task.Delay(1500); }
                if (place == "page") FocusAddress(); else OpenCommandAddress();
            }
            await Task.Delay(500);
            if (VisualTree.FindChild<TextBox>(AddressBox) is not { } box) { App.Debug("address: no box"); continue; }
            foreach (var c in word) { TypeIntoAddress(box, c.ToString()); await Task.Delay(40); }
            await Task.Delay(450);
            bool open = AddressBox.IsSuggestionListOpen;
            if (open) opened++;
            foreach (var popup in Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot))
                if (popup.Child is Border { ActualHeight: > 0 } list)
                    App.Debug($"address: list {BoundsInWindow(list)} field {BoundsInWindow(AddressField)}");
            foreach (var _ in word.Take(3)) { TypeIntoAddress(box, "\b"); await Task.Delay(40); }
            App.Debug($"address: {round} {place} '{word}' keyboard {AddressHasKeyboard} open {open}");
            _addressEdited = round % 2 == 0;
            MoreButton.Focus(FocusState.Programmatic);
            await Task.Delay(400);
        }
        App.Debug($"address: done, {opened} lists");
    }

    /// With DUNGAW_DEBUG_CLOSE set to a number: the side at the edge is brought out, the
    /// pointer leaves it, and that many milliseconds later the window closes, with a page
    /// open. The side starts to go at 350 and is gone by 520.
    /// Or, for "form", "menu" or "extensions": closes with that flyout still open, as from
    /// the taskbar ("form-own": as from Dungaw's own close button).
    internal async void CheckClosing(string afterMs)
    {
        await Task.Delay(2000);
        CloseOverlays();
        if (!int.TryParse(afterMs, out _))
        {
            if (afterMs.StartsWith("form")) EditSpace(_space, null);
            else if (afterMs == "menu")
            {
                var menu = Look.GlassLook.Dress(new MenuFlyout());
                menu.Items.Add(new MenuFlyoutItem { Text = "Check" });
                ShowFrom(menu, MoreButton);
            }
            else await ShowExtensionsFlyoutAsync();
            await Task.Delay(1200);
            App.Debug($"closing: {Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot).Count} popups open");
            if (afterMs.EndsWith("-own")) Close();
            else PostMessage(WinRT.Interop.WindowNative.GetWindowHandle(this), 0x0010, 0, 0);
            return;
        }
        if (_tabs.Selected is { } tab) Run(Go(tab, "https://example.com/"));
        await Task.Delay(2500);
        OnEdgeStripEntered(EdgeStrip, null!);
        await Task.Delay(500);
        App.Debug($"closing: side out {_sidebarAtEdge}, held {SidebarHeld()}");
        OnSidebarPointerExited(Sidebar, null!);
        await Task.Delay(int.Parse(afterMs));
        Close();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool PostMessage(nint window, uint message, nint w, nint l);
}
