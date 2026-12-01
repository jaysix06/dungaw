using Microsoft.Web.WebView2.Core;
using Dungaw.Extensions;

namespace Dungaw.Tabs;

public sealed record ExtensionInfo(string Id, string Name, string Version, bool Enabled, bool Pinned,
    bool Unpacked, string? PopupUrl, string? IconPath);

/// Chrome extensions, on WebView2's own extension support: added from a Chrome
/// Web Store link (downloaded, its signature checked, unpacked with its store id)
/// or from a folder you're working on. They run in the everyday profile only.
public sealed class ExtensionManager(Pages pages, AppState state)
{
    static readonly string Root = Directory.CreateDirectory(AppInfo.PathFor("Extensions")).FullName;
    static readonly HttpClient Http = AppInfo.CreateHttpClient(TimeSpan.FromMinutes(3));

    /// What went wrong, for the person who tried: the package's own reason, or a plain sentence.
    public static string Explain(Exception ex)
    {
        if (ex is CrxException) return ex.Message;
        App.Debug("extensions: " + ex.Message);
        return "That didn't work. Try again in a moment.";
    }

    /// Adds Dungaw's compatibility script to the extensions added from the store
    /// (not folders you work on), before the engine loads them: for those added
    /// before it existed, and in case it changed since.
    public static void PrepareInstalled()
    {
        try
        {
            foreach (var folder in Directory.EnumerateDirectories(Root))
                if (Compat.Apply(folder))
                {
                    Changed.Add(folder);
                    App.Debug($"extensions: compatibility script added to {Path.GetFileName(folder)}");
                }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { App.WriteCrash(ex); }
    }

    /// Folders PrepareInstalled changed. The engine keeps running an extension's
    /// background as it was when added, so these are added again (over the top,
    /// not removed first, which would wipe the extension's data, Bitwarden's vault).
    static readonly List<string> Changed = [];

    string FolderOf(string id) =>
        state.Settings.UnpackedExtensions.TryGetValue(id, out var dev) ? dev : Path.Combine(Root, id);

    /// With any extension added, gets their page view going at launch, so what
    /// they open has somewhere to come through from the start.
    public async void Start()
    {
        if (state.Settings.UnpackedExtensions.Count == 0 && !Directory.EnumerateDirectories(Root).Any()) return;
        try
        {
            var profile = await pages.DefaultProfileAsync();
            foreach (var folder in Changed.ToList())
            {
                Changed.Remove(folder);
                var added = await profile.AddBrowserExtensionAsync(folder);
                App.Debug($"extensions: added {added.Id} again, with the compatibility script");
            }
        }
        catch (Exception ex) { App.WriteCrash(ex); }
    }

    readonly Dictionary<string, string?> _popupPaths = [];

    /// Whether an address is an extension's own popup page (its toolbar popup),
    /// which it opens in a window of its own to pop it out: Bitwarden's passkey
    /// and login prompts, for one.
    public bool IsPopupPage(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != "chrome-extension") return false;
        if (!_popupPaths.TryGetValue(uri.Host, out var popup))
        {
            var folder = FolderOf(uri.Host);
            popup = Directory.Exists(folder) ? Unpacker.Read(folder)?.PopupPath?.TrimStart('/') : null;
            _popupPaths[uri.Host] = popup;
        }
        return popup is not null && uri.AbsolutePath.TrimStart('/').Equals(popup, StringComparison.OrdinalIgnoreCase);
    }

    public async Task<List<ExtensionInfo>> ListAsync()
    {
        var profile = await pages.DefaultProfileAsync();
        App.Debug("extensions: got profile " + profile.ProfileName);
        var all = await profile.GetBrowserExtensionsAsync();
        App.Debug($"extensions: engine has {all.Count}");
        var list = new List<ExtensionInfo>();
        _popupPaths.Clear();
        foreach (var ext in all)
        {
            var folder = FolderOf(ext.Id);
            // Only what you added: the engine's own built-ins (PDF viewer, clipboard) aren't yours to manage.
            if (!Directory.Exists(folder)) continue;
            var manifest = Unpacker.Read(folder);
            list.Add(new ExtensionInfo(
                ext.Id,
                manifest?.Name ?? ext.Name,
                manifest?.Version ?? "",
                ext.IsEnabled,
                state.Settings.PinnedExtensions.Contains(ext.Id),
                state.Settings.UnpackedExtensions.ContainsKey(ext.Id),
                manifest?.PopupPath is { } popup ? $"chrome-extension://{ext.Id}/{popup.TrimStart('/')}" : null,
                manifest?.IconPath is { } icon && File.Exists(icon) ? icon : null));
        }
        return list.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// From a Chrome Web Store link (or an id): download, check, unpack, add.
    public async Task<string> AddFromStoreAsync(string link)
    {
        var id = Crx.IdFromLink(link) ?? throw new CrxException("That isn't a Chrome Web Store link or extension id.");
        var environment = await pages.EnvironmentAsync();
        var version = environment.BrowserVersionString.Split(' ')[0];
        var url = $"https://clients2.google.com/service/update2/crx?response=redirect&prodversion={version}" +
                  $"&acceptformat=crx3&x=id%3D{id}%26uc";
        byte[] package;
        try { package = await Http.GetByteArrayAsync(url); }
        catch (HttpRequestException e) { throw new CrxException("Couldn't download it from the Chrome Web Store (" + e.Message + ")."); }
        if (package.Length == 0) throw new CrxException("The Chrome Web Store has no such extension.");
        var (archive, key) = await Task.Run(() => Crx.VerifyWithKey(package, id));
        var folder = Path.Combine(Root, id);
        var profile = await pages.DefaultProfileAsync();
        await RemoveFromProfileAsync(profile, id);
        await Task.Run(() => Unpacker.Unpack(archive, key, folder));
        var added = await profile.AddBrowserExtensionAsync(folder);
        state.Settings.UnpackedExtensions.Remove(added.Id);
        state.SettingsChanged();
        return Unpacker.Read(folder)?.Name ?? added.Name;
    }

    /// A folder with a manifest.json, for developing an extension (Reload picks up changes).
    public async Task<string> AddUnpackedAsync(string folder)
    {
        if (!File.Exists(Path.Combine(folder, "manifest.json"))) throw new CrxException("That folder has no manifest.json.");
        var profile = await pages.DefaultProfileAsync();
        var added = await profile.AddBrowserExtensionAsync(folder);
        state.Settings.UnpackedExtensions[added.Id] = folder;
        state.SettingsChanged();
        return Unpacker.Read(folder)?.Name ?? added.Name;
    }

    public async Task ReloadAsync(string id)
    {
        if (!state.Settings.UnpackedExtensions.TryGetValue(id, out var folder)) return;
        var profile = await pages.DefaultProfileAsync();
        await RemoveFromProfileAsync(profile, id);
        await profile.AddBrowserExtensionAsync(folder);
    }

    public async Task SetEnabledAsync(string id, bool on)
    {
        var profile = await pages.DefaultProfileAsync();
        var ext = (await profile.GetBrowserExtensionsAsync()).FirstOrDefault(e => e.Id == id);
        if (ext is not null) await ext.EnableAsync(on);
    }

    public async Task RemoveAsync(string id)
    {
        var profile = await pages.DefaultProfileAsync();
        await RemoveFromProfileAsync(profile, id);
        state.Settings.PinnedExtensions.Remove(id);
        bool wasUnpacked = state.Settings.UnpackedExtensions.Remove(id);
        state.SettingsChanged();
        // A store extension's copy goes too; a folder you were developing stays yours.
        var folder = Path.Combine(Root, id);
        if (!wasUnpacked && Directory.Exists(folder))
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
    }

    public void SetPinned(string id, bool pinned)
    {
        state.Settings.PinnedExtensions.Remove(id);
        if (pinned) state.Settings.PinnedExtensions.Add(id);
        state.SettingsChanged();
    }

    static async Task RemoveFromProfileAsync(CoreWebView2Profile profile, string id)
    {
        foreach (var ext in await profile.GetBrowserExtensionsAsync())
            if (ext.Id == id) await ext.RemoveAsync();
    }
}
