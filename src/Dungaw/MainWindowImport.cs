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
        if (await PickBookmarksFileAsync() is { } path) await ImportAsync(Path.GetFileName(path), () => BookmarkImport.FromFile(path));
    }

    /// A bookmarks file chosen by hand; null when none was.
    async Task<string?> PickBookmarksFileAsync()
    {
        var picker = new FileOpenPicker(AppWindow.Id) { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        // The HTML file browsers export, or a Chromium profile's Bookmarks file (it has no extension).
        foreach (var ext in new[] { ".html", ".htm", "*" }) picker.FileTypeFilter.Add(ext);
        return (await picker.PickSingleFileAsync())?.Path;
    }

    /// Reads the bookmarks on another thread and keeps those that are new. Throws
    /// when they can't be read (BookmarkImport.IsUnreadable).
    async Task<ImportResult> KeepBookmarksAsync(Func<List<ImportedBookmark>> read)
    {
        var found = await Task.Run(read);
        int added = _state.Bookmarks.AddMany(found);
        _bookmarksPanel?.Refresh();
        return new(found.Count, added);
    }

    async Task ImportAsync(string from, Func<List<ImportedBookmark>> read)
    {
        ImportResult result;
        try { result = await KeepBookmarksAsync(read); }
        catch (Exception e) when (BookmarkImport.IsUnreadable(e))
        {
            App.Debug("import: " + e.Message);
            ShowNotice($"Couldn't read bookmarks from {from}.");
            return;
        }
        ShowNotice(BookmarkImport.Outcome(result.Found, result.Added, from));
    }
}

/// What an import found, and how many of those were new.
public readonly record struct ImportResult(int Found, int Added);
