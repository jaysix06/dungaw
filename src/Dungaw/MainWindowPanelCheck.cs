using Dungaw.Shield;

namespace Dungaw;

/// For whoever is checking a build (an ahead-of-time compiled one most of all):
/// with DUNGAW_DEBUG and DUNGAW_DEBUG_PANELS set, the window opens each panel,
/// flyout and Settings section in turn and writes to debug.log how each went.
/// Use a throwaway profile (DUNGAW_PROFILE): it adds a bookmark, a hidden
/// element and a site choice for the page in front, and an extension from a
/// folder, so the lists have rows.
public sealed partial class MainWindow
{
    internal async void CheckPanels()
    {
        for (int i = 0; i < 30 && WebTab() is null; i++) await Task.Delay(500);
        await Task.Delay(1000);
        if (WebTab() is { } tab)
        {
            var host = Domains.HostOf(tab.PageUrl);
            if (_state.Bookmarks.Find(tab.Url) is null) _state.Bookmarks.Toggle(tab.Url, tab.Title, DateTime.UtcNow);
            _state.Hidden.Add(host, ".dungaw-check", DateTime.UtcNow);
            _state.Sites.SetDecision(host, "Camera", Store.SiteDecision.Block);
            App.Debug($"panels: rows added for {host}");
        }
        else App.Debug("panels: no page in front, so the lists stay as they are");
        // An extension, so its flyout has a row: listing one crashed published builds.
        try
        {
            var folder = AppInfo.PathFor("check-extension");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "manifest.json"),
                """{ "manifest_version": 3, "name": "Dungaw check", "version": "1.0", "action": { "default_popup": "popup.html" } }""");
            File.WriteAllText(Path.Combine(folder, "popup.html"), "<!doctype html><body>Dungaw check</body>");
            await Extensions.AddUnpackedAsync(folder);
            App.Debug("panels: extension added");
        }
        catch (Exception e) { App.Debug($"panels: no extension added ({e.Message})"); }
        Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase? tabMenu = null;
        string ground = LookNow.GroundNow;
        (string Name, Action Open)[] steps =
        [
            // Everything after this is recorded (Settings › Advanced › Record a log).
            ("record a log", () => SettingsView.CheckRecording(true)),
            ("history", OpenHistory),
            ("bookmarks", OpenBookmarks),
            ("downloads", OpenDownloads),
            ("hidden", OpenHidden),
            ("switcher", OpenSwitcher),
            ("extensions", () => Run(ShowExtensionsFlyoutAsync())),
            ("shield", () => ShieldButton.Flyout?.ShowAt(ShieldButton)),
            ("window menu", () => { ShieldButton.Flyout?.Hide(); CloseOverlays(); if (Sidebar.ActualWidth > 0 || _state.Settings.TabsOnTop) MoreButton.Flyout?.ShowAt(MoreButton); }),
            ("tab menu", () =>
            {
                MoreButton.Flyout?.Hide();
                if (Sidebar.ActualWidth > 0 && _tabs.Selected is { } tab && Look.VisualTree.FindChild<Microsoft.UI.Xaml.FrameworkElement>(Root, r => r.DataContext == tab && r.ContextFlyout is not null) is { } row)
                    (tabMenu = row.ContextFlyout).ShowAt(row);
            }),
            ("command address", () => { tabMenu?.Hide(); OpenCommandAddress(); }),
            ("side at the edge", () => { CloseCommandAddress(); if (EdgeStrip.Visibility == Microsoft.UI.Xaml.Visibility.Visible) OnEdgeStripEntered(EdgeStrip, null!); }),
            ("address suggestions", () => { CloseOverlays(); AddressBox.Text = "exa"; Suggest(AddressBox); AddressBox.IsSuggestionListOpen = true; }),
            ("settings", OpenSettings),
            .. SettingsView.SectionTags.Select(tag => ("settings " + tag, (Action)(() => SettingsView.ShowSectionNamed(tag)))),
            ("drop-down", () =>
            {
                SettingsView.ShowSectionNamed("Appearance");
                SettingsView.UpdateLayout();
                if (Look.VisualTree.FindChild<Microsoft.UI.Xaml.Controls.ComboBox>(SettingsView, c => c.Name == "WindowButtonsBox") is { } choice) choice.IsDropDownOpen = true;
            }),
            // The ground changes under what's open: solid cards become Mica, or the other way, and back.
            ("other ground", () => { ground = LookNow.GroundNow; LookNow.Ground = ground == "solid" ? "mica" : "solid"; ApplyBackdrop(); }),
            ("own ground again", () => { LookNow.Ground = ground; ApplyBackdrop(); }),
            ("update lists", () => SettingsView.CheckUpdateLists()),
            // Both kinds of list the search hands its box: matches, and "No setting matches".
            ("settings search", () => SettingsView.CheckSearch("dark")),
            ("settings search, nothing found", () => SettingsView.CheckSearch("zzqx")),
            ("stop recording", () => SettingsView.CheckRecording(false)),
            // These stay over whatever comes after them, so they come last.
            ("welcome", OpenWelcome),
            ("whats new", () => { CloseOverlays(); WhatsNewView.Open(ReleaseNotes.UpTo(WhatsNewPanel.Bundled, AppInfo.Version), null, afterUpdate: false); }),
            ("space", () => EditSpace(_space, null)),
        ];
        foreach (var (name, open) in steps)
        {
            CrashWatch.Step("check: " + name);
            try { open(); App.Debug("panels: " + name); }
            catch (Exception e) { App.Debug($"panels: {name} FAILED {e}"); }
            await Task.Delay(1500);
        }
        CloseOverlays();
        App.Debug("panels: done" + (LogRecorder.FilePath is { } log ? $", recorded {new FileInfo(log).Length:N0} bytes in {log}" : ""));
    }
}
