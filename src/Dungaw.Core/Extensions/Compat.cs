using System.Text.Json;
using System.Text.Json.Nodes;

namespace Dungaw.Extensions;

/// A small script Dungaw runs in an extension's background before the extension's
/// own, filling in what the WebView2 engine leaves out of Chrome's extension APIs:
///
/// - chrome.windows.create makes the window but gives back nothing, so an
///   extension that needs the window (Bitwarden, for passkeys) gives up. The script
///   finds the window it made and gives that back.
/// - Registered content scripts are kept from one run to the next, so registering
///   them again at start fails ("Duplicate script ID") and the extension's start-up
///   stops there (Bitwarden's passkey scripts are then left loaded twice in pages).
///   The script removes the old registration first.
///
/// It's wired in through the manifest: the background service worker becomes a
/// small file that loads this script, then the extension's own.
public static class Compat
{
    public const string ScriptFile = "dungaw-compat.js";
    public const string WorkerFile = "dungaw-background.js";

    /// Bumped whenever Script changes: the engine keeps running an extension's
    /// worker as it first registered it until the extension's version changes, so
    /// Dungaw puts this in the version (2026.11.0 runs as 2026.11.0.1), keeping
    /// the extension's own as its display version.
    public const int Revision = 2;

    /// Adds the script to the extension in folder, once. True if anything changed.
    public static bool Apply(string folder)
    {
        var manifestPath = Path.Combine(folder, "manifest.json");
        if (!File.Exists(manifestPath)) return false;
        JsonObject manifest;
        try
        {
            manifest = JsonNode.Parse(File.ReadAllText(manifestPath),
                documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })!.AsObject();
        }
        catch (JsonException) { return false; }
        if (manifest["background"] is not JsonObject background
            || background["service_worker"]?.GetValue<string>() is not { Length: > 0 } worker) return false;

        bool changed = false, manifestChanged = false;
        var scriptPath = Path.Combine(folder, ScriptFile);
        if (!File.Exists(scriptPath) || File.ReadAllText(scriptPath) != Script)
        {
            File.WriteAllText(scriptPath, Script);
            changed = true;
        }
        if (worker != WorkerFile)
        {
            bool module = background["type"]?.GetValue<string>() == "module";
            var original = JsonSerializer.Serialize("./" + worker.TrimStart('/'));
            File.WriteAllText(Path.Combine(folder, WorkerFile), module
                ? $"// Dungaw: its compatibility script first, then the extension's own background.\nimport \"./{ScriptFile}\";\nimport {original};\n"
                : $"// Dungaw: its compatibility script first, then the extension's own background.\nimportScripts(\"{ScriptFile}\", {original});\n");
            background["service_worker"] = WorkerFile;
            manifestChanged = true;
        }
        if (manifest["version"]?.GetValue<string>() is { Length: > 0 } version)
        {
            var own = manifest[OriginalVersionKey]?.GetValue<string>() ?? version;
            var marked = Marked(own);
            if (marked != version)
            {
                manifest[OriginalVersionKey] = own;
                manifest["version_name"] ??= own;
                manifest["version"] = marked;
                manifestChanged = true;
            }
        }
        if (manifestChanged)
            File.WriteAllText(manifestPath, manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        return changed || manifestChanged;
    }

    const string OriginalVersionKey = "dungaw_original_version";

    /// The version the engine sees: the extension's own with Revision as a fourth
    /// part. One that already has four parts is left as it is.
    public static string Marked(string version) =>
        version.Split('.').Length < 4 ? $"{version}.{Revision}" : version;

    /// The extension's own background worker, before Dungaw wired in its script.
    public static string? OriginalWorker(string folder)
    {
        var path = Path.Combine(folder, WorkerFile);
        if (!File.Exists(path)) return null;
        var text = File.ReadAllText(path);
        int end = text.LastIndexOf('"'), start = end > 0 ? text.LastIndexOf('"', end - 1) : -1;
        return start >= 0 ? text[(start + 1)..end].TrimStart('.', '/') : null;
    }

    public const string Script = """
        // Dungaw's compatibility script: fills in what the WebView2 engine leaves out of
        // Chrome's extension APIs. Runs before the extension's own background code.
        (() => {
          if (self.__dungawCompat) return;
          self.__dungawCompat = true;
          const wait = ms => new Promise(r => setTimeout(r, ms));

          // chrome.windows.create makes the window but gives back nothing: find the
          // window showing the address it was asked for, and give that back.
          const windows = chrome.windows;
          if (windows && windows.create) {
            const create = windows.create.bind(windows);
            const claimed = new Set();
            const strip = u => (u || "").split("#")[0];
            const find = async address => {
              for (let i = 0; i < 60; i++) {
                const all = await windows.getAll({ populate: true }).catch(() => []);
                const shows = (w, same) => (w.tabs || []).some(t => same(t.url || t.pendingUrl || "", address));
                const hit = all.find(w => !claimed.has(w.id) && shows(w, (a, b) => a === b))
                  || all.find(w => !claimed.has(w.id) && shows(w, (a, b) => strip(a) === strip(b)));
                if (hit) { claimed.add(hit.id); return hit; }
                await wait(50);
              }
              return undefined;
            };
            windows.onRemoved.addListener(id => claimed.delete(id));
            windows.create = function (options, callback) {
              const opts = options || {};
              const url = Array.isArray(opts.url) ? opts.url[0] : opts.url;
              const address = url ? new URL(url, chrome.runtime.getURL("/")).href : undefined;
              const work = create(opts).then(made => made || (address ? find(address) : undefined));
              if (typeof callback === "function") { work.then(callback, () => callback(undefined)); return undefined; }
              return work;
            };
          }

          // Registered content scripts outlive the browser here, so registering them
          // again at start fails: take the old registration away first.
          const scripting = chrome.scripting;
          if (scripting && scripting.registerContentScripts && scripting.unregisterContentScripts) {
            const register = scripting.registerContentScripts.bind(scripting);
            const unregister = scripting.unregisterContentScripts.bind(scripting);
            scripting.registerContentScripts = function (scripts, callback) {
              const ids = (scripts || []).map(s => s.id).filter(Boolean);
              const work = (ids.length ? unregister({ ids }).catch(() => {}) : Promise.resolve()).then(() => register(scripts));
              if (typeof callback === "function") { work.then(() => callback(), () => callback()); return undefined; }
              return work;
            };
          }

          console.info("Dungaw compatibility script active");
        })();
        """;
}
