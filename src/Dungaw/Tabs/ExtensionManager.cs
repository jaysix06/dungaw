using Microsoft.Web.WebView2.Core;
using Dungaw.Extensions;

namespace Dungaw.Tabs;

public sealed record ExtensionInfo(string Id, string Name, string Version, bool Enabled, bool Pinned,
    bool Unpacked, string? PopupUrl, string? IconPath);

/// Chrome extensions, on WebView2's own extension support: added from a Chrome
/// Web Store link (downloaded, its signature checked, unpacked with its store id)
/// or from a folder you're working on. They're installed in the first space's
/// profile, and copied into each other space's as its first page opens (each
/// copy with its own data: signed in to Bitwarden in one space, not the others).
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
            foreach (var folder in Changed)
            {
                var added = await profile.AddBrowserExtensionAsync(folder);
                App.Debug($"extensions: added {added.Id} again, with the compatibility script");
            }
        }
        catch (Exception ex) { App.WriteCrash(ex); }
    }

    // ------------------------------------------------------------ in every space

    /// Bumped whenever what's installed changes, so a space's profile is brought
    /// in line again the next time it opens.
    int _generation;
    readonly Dictionary<string, int> _followed = [];

    /// A space's profile is getting a page: the extensions of the first space's
    /// profile put in (turned on or off as they are there), and any removed since
    /// taken out.
    public async Task FollowAsync(CoreWebView2Profile profile)
    {
        try
        {
            var name = profile.ProfileName;
            if (name == Store.SessionState.SharedProfile) return;
            if (_followed.TryGetValue(name, out var seen) && seen == _generation) return;
            _followed[name] = _generation;
            if (state.Settings.UnpackedExtensions.Count == 0 && !Directory.EnumerateDirectories(Root).Any()
                && (await profile.GetBrowserExtensionsAsync()).Count == 0) return;

            var home = await (await pages.DefaultProfileAsync()).GetBrowserExtensionsAsync();
            var mine = (await profile.GetBrowserExtensionsAsync()).ToDictionary(e => e.Id);
            foreach (var ext in home)
            {
                var folder = FolderOf(ext.Id);
                if (!Directory.Exists(folder)) continue; // the engine's own
                // Added afresh, or again over the top where its folder changed since it was put in.
                if (!mine.TryGetValue(ext.Id, out var copy) || Changed.Contains(folder) && !_refreshed.Contains((name, ext.Id)))
                {
                    copy = await profile.AddBrowserExtensionAsync(folder);
                    _refreshed.Add((name, ext.Id));
                    App.Debug($"extensions: {ext.Id} put into {name}");
                }
                if (copy.IsEnabled != ext.IsEnabled) await copy.EnableAsync(ext.IsEnabled);
            }
            var kept = home.Select(e => e.Id).ToHashSet();
            foreach (var (id, copy) in mine)
                if (!kept.Contains(id)) await copy.RemoveAsync();
        }
        catch (Exception ex) { App.WriteCrash(ex); }
    }

    /// Profiles an extension changed with the compatibility script was put into again this run.
    readonly HashSet<(string Profile, string Id)> _refreshed = [];

    /// The first space's profile, then every other space's that has a page open
    /// now (the rest catch up as they open).
    async Task<List<CoreWebView2Profile>> ProfilesAsync()
    {
        var home = await pages.DefaultProfileAsync();
        var list = new List<CoreWebView2Profile> { home };
        list.AddRange(pages.OpenProfiles().Where(p => p.ProfileName != home.ProfileName));
        _generation++;
        foreach (var p in list) _followed[p.ProfileName] = _generation;
        return list;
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
        var profiles = await ProfilesAsync();
        foreach (var p in profiles) await RemoveFromProfileAsync(p, id);
        await Task.Run(() => Unpacker.Unpack(archive, key, folder));
        CoreWebView2BrowserExtension added = null!;
        foreach (var p in profiles)
        {
            var copy = await p.AddBrowserExtensionAsync(folder);
            if (p == profiles[0]) added = copy;
        }
        state.Settings.UnpackedExtensions.Remove(added.Id);
        state.SettingsChanged();
        return Unpacker.Read(folder)?.Name ?? added.Name;
    }

    /// A folder with a manifest.json, for developing an extension (Reload picks up changes).
    public async Task<string> AddUnpackedAsync(string folder)
    {
        if (!File.Exists(Path.Combine(folder, "manifest.json"))) throw new CrxException("That folder has no manifest.json.");
        var profiles = await ProfilesAsync();
        var added = await profiles[0].AddBrowserExtensionAsync(folder);
        foreach (var p in profiles.Skip(1)) await p.AddBrowserExtensionAsync(folder);
        state.Settings.UnpackedExtensions[added.Id] = folder;
        state.SettingsChanged();
        return Unpacker.Read(folder)?.Name ?? added.Name;
    }

    public async Task ReloadAsync(string id)
    {
        if (!state.Settings.UnpackedExtensions.TryGetValue(id, out var folder)) return;
        foreach (var profile in await ProfilesAsync())
        {
            await RemoveFromProfileAsync(profile, id);
            await profile.AddBrowserExtensionAsync(folder);
        }
    }

    public async Task SetEnabledAsync(string id, bool on)
    {
        foreach (var profile in await ProfilesAsync())
        {
            var ext = (await profile.GetBrowserExtensionsAsync()).FirstOrDefault(e => e.Id == id);
            if (ext is not null) await ext.EnableAsync(on);
        }
    }

    public async Task RemoveAsync(string id)
    {
        foreach (var profile in await ProfilesAsync()) await RemoveFromProfileAsync(profile, id);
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
