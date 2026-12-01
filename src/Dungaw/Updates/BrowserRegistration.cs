using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Dungaw.Updates;

/// Tells Windows that an installed Dungaw is a web browser, so it is offered in
/// Settings › Apps › Default apps (and in "Open with" for web pages). Windows
/// never lets an app make itself the default: this only puts Dungaw on the list,
/// and the choice stays with the person.
///
/// Everything is written for the current user (no admin prompt), when the
/// installer puts Dungaw in place or updates it, and checked at each start of
/// an installed copy in case it went missing. Uninstalling takes it all away.
/// A copy run from a build folder registers nothing.
public static class BrowserRegistration
{
    const string ClientKey = @"Software\Clients\StartMenuInternet\" + AppInfo.Name;
    const string ProgId = AppInfo.Name + "HTML";
    const string ProgIdKey = @"Software\Classes\" + ProgId;
    const string Registered = @"Software\RegisteredApplications";

    /// What a browser can open: web addresses, and web pages and PDFs on disk.
    static readonly string[] Schemes = ["http", "https"];
    static readonly string[] Files = [".htm", ".html", ".shtml", ".xht", ".xhtml", ".pdf"];

    /// The installed copy's own path, or null when this copy wasn't installed
    /// (the installer keeps the app in a "current" folder beside Update.exe).
    static string? InstalledExe()
    {
        var exe = Environment.ProcessPath;
        var folder = Path.GetDirectoryName(exe);
        if (exe is null || folder is null || !string.Equals(Path.GetFileName(folder), "current", StringComparison.OrdinalIgnoreCase))
            return null;
        var root = Path.GetDirectoryName(folder);
        return root is not null && File.Exists(Path.Combine(root, "Update.exe")) ? exe : null;
    }

    /// At each start: registers an installed copy again if anything is missing or points elsewhere.
    public static void Refresh()
    {
        if (InstalledExe() is not { } exe) return;
        try
        {
            using var command = Registry.CurrentUser.OpenSubKey(ProgIdKey + @"\shell\open\command");
            using var registered = Registry.CurrentUser.OpenSubKey(Registered);
            if (command?.GetValue(null) as string == OpenCommand(exe) && registered?.GetValue(AppInfo.Name) is string) return;
            Register(exe);
        }
        catch (Exception ex) { App.Debug("browser registration: " + ex.Message); }
    }

    /// From the installer, after installing or updating.
    public static void Register()
    {
        if (InstalledExe() is { } exe) Register(exe);
    }

    static string OpenCommand(string exe) => $"\"{exe}\" \"%1\"";

    static void Register(string exe)
    {
        string icon = $"\"{exe}\",0";
        var user = Registry.CurrentUser;

        // What a link or page file opens with.
        using (var progId = user.CreateSubKey(ProgIdKey))
        {
            progId.SetValue(null, $"{AppInfo.Name} HTML Document");
            using (var key = progId.CreateSubKey("DefaultIcon")) key.SetValue(null, icon);
            using (var key = progId.CreateSubKey(@"shell\open\command")) key.SetValue(null, OpenCommand(exe));
            using (var app = progId.CreateSubKey("Application"))
            {
                app.SetValue("ApplicationName", AppInfo.Name);
                app.SetValue("ApplicationIcon", icon);
            }
        }

        // Dungaw as a browser, and what it can open.
        using (var client = user.CreateSubKey(ClientKey))
        {
            client.SetValue(null, AppInfo.Name);
            using (var key = client.CreateSubKey("DefaultIcon")) key.SetValue(null, icon);
            using (var key = client.CreateSubKey(@"shell\open\command")) key.SetValue(null, $"\"{exe}\"");
            using var capabilities = client.CreateSubKey("Capabilities");
            capabilities.SetValue("ApplicationName", AppInfo.Name);
            capabilities.SetValue("ApplicationDescription", "A minimal, quiet web browser for Windows.");
            capabilities.SetValue("ApplicationIcon", icon);
            using (var key = capabilities.CreateSubKey("StartMenu")) key.SetValue("StartMenuInternet", AppInfo.Name);
            using (var key = capabilities.CreateSubKey("URLAssociations"))
                foreach (var scheme in Schemes) key.SetValue(scheme, ProgId);
            using (var key = capabilities.CreateSubKey("FileAssociations"))
                foreach (var file in Files) key.SetValue(file, ProgId);
        }

        // The list Settings › Default apps reads.
        using (var registered = user.CreateSubKey(Registered))
            registered.SetValue(AppInfo.Name, ClientKey + @"\Capabilities");

        // A page file can be opened with Dungaw from "Open with" too.
        foreach (var file in Files)
            using (var key = user.CreateSubKey($@"Software\Classes\{file}\OpenWithProgids"))
                key.SetValue(ProgId, Array.Empty<byte>(), RegistryValueKind.None);

        Announce();
    }

    /// From the installer, before uninstalling.
    public static void Unregister()
    {
        var user = Registry.CurrentUser;
        user.DeleteSubKeyTree(ClientKey, throwOnMissingSubKey: false);
        user.DeleteSubKeyTree(ProgIdKey, throwOnMissingSubKey: false);
        using (var registered = user.OpenSubKey(Registered, writable: true))
            registered?.DeleteValue(AppInfo.Name, throwOnMissingValue: false);
        foreach (var file in Files)
            using (var key = user.OpenSubKey($@"Software\Classes\{file}\OpenWithProgids", writable: true))
                key?.DeleteValue(ProgId, throwOnMissingValue: false);
        Announce();
    }

    /// Windows reads file and link associations once and keeps them: this asks it to read them again.
    static void Announce() => SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0, 0, 0);

    [DllImport("shell32.dll")]
    static extern void SHChangeNotify(int eventId, uint flags, nint item1, nint item2);
}
