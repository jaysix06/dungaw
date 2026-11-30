using Dungaw.Extensions;
using Xunit;

namespace Dungaw.Tests;

public class CompatTests : IDisposable
{
    readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "dungaw-compat-" + Guid.NewGuid())).FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    void Manifest(string json) => File.WriteAllText(Path.Combine(_folder, "manifest.json"), json);
    string Read(string file) => File.ReadAllText(Path.Combine(_folder, file));

    [Fact]
    public void WiresTheScriptInBeforeAClassicWorker()
    {
        Manifest("""{ "manifest_version": 3, "name": "X", "background": { "service_worker": "background.js" } }""");
        Assert.True(Compat.Apply(_folder));
        Assert.Contains("\"service_worker\": \"dungaw-background.js\"", Read("manifest.json"));
        Assert.Contains("importScripts(\"dungaw-compat.js\", \"./background.js\")", Read(Compat.WorkerFile));
        Assert.Equal(Compat.Script, Read(Compat.ScriptFile));
        Assert.Equal("background.js", Compat.OriginalWorker(_folder));
    }

    [Fact]
    public void ImportsForAModuleWorker()
    {
        Manifest("""{ "background": { "service_worker": "sw/main.js", "type": "module" } }""");
        Assert.True(Compat.Apply(_folder));
        var worker = Read(Compat.WorkerFile);
        Assert.Contains("import \"./dungaw-compat.js\";", worker);
        Assert.Contains("import \"./sw/main.js\";", worker);
    }

    [Fact]
    public void AppliesOnlyOnce()
    {
        Manifest("""{ "background": { "service_worker": "background.js" } }""");
        Assert.True(Compat.Apply(_folder));
        var manifest = Read("manifest.json");
        Assert.False(Compat.Apply(_folder));
        Assert.Equal(manifest, Read("manifest.json"));
        Assert.Contains("\"./background.js\"", Read(Compat.WorkerFile));
    }

    [Fact]
    public void UpdatesAnOlderScript()
    {
        Manifest("""{ "background": { "service_worker": "background.js" } }""");
        Compat.Apply(_folder);
        File.WriteAllText(Path.Combine(_folder, Compat.ScriptFile), "// older");
        Assert.True(Compat.Apply(_folder));
        Assert.Equal(Compat.Script, Read(Compat.ScriptFile));
    }

    [Fact]
    public void MarksTheVersionSoTheWorkerIsRegisteredAgain()
    {
        Manifest("""{ "name": "X", "version": "2026.11.0", "background": { "service_worker": "background.js" } }""");
        Compat.Apply(_folder);
        var manifest = Read("manifest.json");
        Assert.Contains($"\"version\": \"2026.11.0.{Compat.Revision}\"", manifest);
        Assert.Contains("\"version_name\": \"2026.11.0\"", manifest);
        Assert.Equal("2026.11.0", Unpacker.Read(_folder)!.Version);
        Assert.False(Compat.Apply(_folder));
    }

    [Fact]
    public void KeepsAnExtensionsOwnDisplayVersion()
    {
        Manifest("""{ "version": "1.2", "version_name": "1.2 beta", "background": { "service_worker": "bg.js" } }""");
        Compat.Apply(_folder);
        Assert.Equal("1.2 beta", Unpacker.Read(_folder)!.Version);
        Assert.Contains($"\"version\": \"1.2.{Compat.Revision}\"", Read("manifest.json"));
    }

    [Fact]
    public void LeavesFourPartVersionsAlone() => Assert.Equal("1.2.3.4", Compat.Marked("1.2.3.4"));

    [Fact]
    public void LeavesExtensionsWithoutAWorkerAlone()
    {
        Manifest("""{ "manifest_version": 3, "name": "No background" }""");
        Assert.False(Compat.Apply(_folder));
        Assert.False(File.Exists(Path.Combine(_folder, Compat.ScriptFile)));
    }
}
