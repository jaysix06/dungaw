namespace Plain;

/// The app's name and where its files live. Renaming the browser starts here.
public static class AppInfo
{
    public const string Name = "Plain";

    /// %LOCALAPPDATA%\Plain — history, session, settings and filter lists.
    /// Nothing the app keeps lives anywhere else.
    public static string DataFolder { get; } = CreateDataFolder();

    public static string PathFor(string fileName) => Path.Combine(DataFolder, fileName);

    static string CreateDataFolder()
    {
        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Name);
        Directory.CreateDirectory(folder);
        return folder;
    }
}
