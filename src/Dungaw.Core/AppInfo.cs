namespace Dungaw;

/// The app's name and where its files live. Renaming the browser starts here.
public static class AppInfo
{
    /// "Dungaw": Tagalog for looking out of a window. In Baybayin, ᜇᜓᜅᜏ᜔.
    public const string Name = "Dungaw";

    /// What the app was called before it had a name; its data is moved over once.
    const string FormerName = "Plain";

    /// For whoever is working on the app: with DUNGAW_PROFILE set, a second copy
    /// runs beside the everyday one, with its own data folder and window.
    /// (Before DataFolder: static fields start in the order they're written.)
    public static string? DevProfile { get; } =
        Environment.GetEnvironmentVariable("DUNGAW_PROFILE") is { Length: > 0 } p ? p : null;

    /// %LOCALAPPDATA%\Dungaw — history, session, settings and filter lists.
    /// Nothing the app keeps lives anywhere else.
    public static string DataFolder { get; } = CreateDataFolder();

    public static string PathFor(string fileName) => Path.Combine(DataFolder, fileName);

    static string CreateDataFolder()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var folder = Path.Combine(local, DevProfile is null ? Name : $"{Name}-{DevProfile}");
        var former = Path.Combine(local, FormerName);
        if (DevProfile is null && !Directory.Exists(folder) && Directory.Exists(former))
        {
            // Tabs, history, settings, cookies and saved passwords come along.
            try { Directory.Move(former, folder); }
            catch (IOException) { /* in use (the old build still running): start fresh */ }
            catch (UnauthorizedAccessException) { }
        }
        Directory.CreateDirectory(folder);
        return folder;
    }
}
