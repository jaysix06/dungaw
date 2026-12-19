using System.Net;

namespace Dungaw.Shield;

/// What a tab shows in place of a page the blocker keeps from opening ($doc and
/// $all rules, and the sites on the malware list): whose page it was, the rule,
/// and Go back or Open it anyway. Plain and quiet, light or dark as the window is.
public static class BlockedPage
{
    public static string Html(string url, string rule)
    {
        var host = Domains.HostOf(url);
        string Text(string s) => WebUtility.HtmlEncode(s);
        // Only a web address is offered as the way on.
        var onward = Domains.IsWeb(url) ? Text(url) : "";
        return $$"""
            <!doctype html>
            <html lang="en"><head><meta charset="utf-8">
            <meta name="color-scheme" content="light dark">
            <title>Blocked: {{Text(host)}}</title>
            <style>
              :root { --bg: #f6f6f7; --card: #ffffff; --ink: #1d1d1f; --muted: #6e6e73; --line: #e3e3e6; --button: #1d1d1f; --on-button: #ffffff; }
              @media (prefers-color-scheme: dark) {
                :root { --bg: #161618; --card: #1f1f22; --ink: #f2f2f4; --muted: #a1a1a6; --line: #2e2e32; --button: #f2f2f4; --on-button: #161618; }
              }
              html, body { height: 100%; margin: 0; }
              body { display: grid; place-items: center; background: var(--bg); color: var(--ink);
                     font: 15px/1.55 "Segoe UI Variable Text", "Segoe UI", system-ui, sans-serif; padding: 24px; box-sizing: border-box; }
              main { max-width: 520px; width: 100%; background: var(--card); border: 1px solid var(--line);
                     border-radius: 18px; padding: 32px 32px 28px; box-shadow: 0 18px 40px rgba(16, 24, 40, .08); }
              h1 { font: 600 22px/1.3 "Segoe UI Variable Display", "Segoe UI", system-ui, sans-serif; margin: 0 0 10px; }
              p { margin: 0 0 14px; color: var(--muted); }
              .host { color: var(--ink); font-weight: 600; word-break: break-all; }
              code { display: block; font: 12px/1.5 "Cascadia Mono", Consolas, monospace; color: var(--muted);
                     background: var(--bg); border-radius: 8px; padding: 8px 10px; word-break: break-all; margin: 0 0 22px; }
              .actions { display: flex; gap: 10px; flex-wrap: wrap; }
              button, a.button { font: inherit; border-radius: 10px; padding: 9px 16px; cursor: pointer; text-decoration: none;
                     border: 1px solid var(--line); background: transparent; color: var(--ink); }
              button.primary { background: var(--button); color: var(--on-button); border-color: var(--button); }
            </style></head>
            <body><main>
              <h1>Dungaw stopped this page</h1>
              <p><span class="host">{{Text(host)}}</span> is on one of the blocker's lists of sites to keep away from: sites that spread malware, run scams or push unwanted downloads, or serve only ads and tracking.</p>
              <code>{{Text(rule)}}</code>
              <div class="actions">
                <button class="primary" onclick="history.length > 1 ? history.back() : window.close()">Go back</button>
                {{(onward.Length > 0 ? $"<a class=\"button\" href=\"{onward}\">Open it anyway</a>" : "")}}
              </div>
            </main></body></html>
            """;
    }
}
