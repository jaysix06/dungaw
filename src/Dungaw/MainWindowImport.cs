using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using Dungaw.Store;

namespace Dungaw;

/// Import bookmarks… (the Bookmarks panel and Settings › Bookmarks bar): the
/// browsers found on this computer, each profile, and From a file… for the HTML
/// file any browser exports (Firefox's included). Files are only read.
public sealed partial class MainWindow
{
    void ShowImportMenu(FrameworkElement anchor)
    {
        var menu = Look.GlassLook.Dress(new MenuFlyout());
        var sources = BookmarkImport.FindSources(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
        foreach (var source in sources)
        {
            var item = new MenuFlyoutItem { Text = "From " + source.Name };
            item.Click += (_, _) => Run(ImportAsync(source.Name, () => BookmarkImport.FromFile(source.Path)));
            menu.Items.Add(item);
        }
        if (sources.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
        var file = new MenuFlyoutItem { Text = "From a file…" };
        file.Click += (_, _) => Run(ImportFromFileAsync());
        menu.Items.Add(file);
        menu.ShowAt(anchor);
    }

    async Task ImportFromFileAsync()
    {
        var picker = new FileOpenPicker(AppWindow.Id) { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        // The HTML file browsers export, or a Chromium profile's Bookmarks file (it has no extension).
        foreach (var ext in new[] { ".html", ".htm", "*" }) picker.FileTypeFilter.Add(ext);
        var picked = await picker.PickSingleFileAsync();
        if (picked is null) return;
        await ImportAsync(Path.GetFileName(picked.Path), () => BookmarkImport.FromFile(picked.Path));
    }

    async Task ImportAsync(string from, Func<List<ImportedBookmark>> read)
    {
        List<ImportedBookmark> found;
        try { found = await Task.Run(read); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
        {
            App.Debug("import: " + e.Message);
            ShowNotice($"Couldn't read bookmarks from {from}.");
            return;
        }
        int added = _state.Bookmarks.AddMany(found);
        _bookmarksPanel?.Refresh();
        ShowNotice(added switch
        {
            0 when found.Count == 0 => $"No bookmarks found in {from}.",
            0 => $"Nothing new from {from}: you have all {Words.Count(found.Count, "bookmark")} already.",
            _ => $"Added {Words.Count(added, "bookmark")} from {from}."
                 + (found.Count > added ? $" {found.Count - added:N0} you had already were left as they are." : ""),
        });
    }
}
