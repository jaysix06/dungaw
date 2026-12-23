using Dungaw.Tabs;

namespace Dungaw;

/// For whoever is checking a build: with DUNGAW_DEBUG and DUNGAW_DEBUG_LIFE set, tabs are
/// closed while their pages are still being made, and then the page engine is ended
/// under an open page, as when it crashes. debug.log says what was left behind and
/// whether pages still open. Use a throwaway profile (DUNGAW_PROFILE): never your own.
public sealed partial class MainWindow
{
    internal async void CheckPageLife()
    {
        if (AppInfo.DevProfile is null) return;
        const string Page = "https://example.com/";
        await Task.Delay(1500);
        CloseOverlays();
        // The first is closed while the engine itself is still starting.
        foreach (int after in new[] { 40, 10, 80, 160, 5, 300 })
        {
            NewTab();
            if (_tabs.Selected is not { } tab) continue;
            Run(Go(tab, Page));
            await Task.Delay(after);
            _tabs.Close(tab);
            if (_tabs.Count == 0) NewTab();
            await Task.Delay(700);
        }
        await Task.Delay(3000);
        App.Debug($"life: {_pages.AwakeTabs.Count(t => !_tabs.All.Contains(t))} pages left running for closed tabs");

        NewTab();
        var open = _tabs.Selected!;
        Run(Go(open, Page));
        await Task.Delay(3000);
        App.Debug($"life: before, page answers {await Answers(open)}");
        for (int round = 1; round <= 2; round++)
        {
            if (_pages.EngineProcessId is not { } engine) { App.Debug("life: no engine"); break; }
            using (var process = System.Diagnostics.Process.GetProcessById((int)engine)) process.Kill();
            await Task.Delay(4000);
            App.Debug($"life: engine ended ({round}), tab still there {_tabs.All.Contains(open)}, page answers {await Answers(open)}");
            NewTab();
            var other = _tabs.Selected!;
            Run(Go(other, Page));
            await Task.Delay(4000);
            App.Debug($"life: a new tab after it ({round}), page answers {await Answers(other)}");
            _tabs.Select(open);
            await Task.Delay(3000);
            App.Debug($"life: back on the first ({round}), page answers {await Answers(open)}");
        }
        NewTab();
        var behind = _tabs.Selected!;
        Run(Go(behind, Page));
        await Task.Delay(2500);
        _tabs.Select(open);
        await Task.Delay(1000);
        Crash(behind);
        await Task.Delay(1500);
        App.Debug($"life: a page behind stopped, asleep {behind.IsAsleep}");
        for (int i = 1; i <= 4; i++)
        {
            Crash(open);
            await Task.Delay(2500);
            App.Debug($"life: the page in front stopped ({i}), page answers {await Answers(open)}");
        }
        Run(_pages.ReloadAsync(open));
        await Task.Delay(2500);
        App.Debug($"life: reloaded by hand, page answers {await Answers(open)}");
        App.Debug("life: done");
    }

    /// Ends a page's own process, as a page that runs out of memory does.
    void Crash(Tab tab)
    {
        try { _ = _pages.CoreOf(tab)?.CallDevToolsProtocolMethodAsync("Page.crash", "{}"); }
        catch (Exception e) { App.Debug("life: " + e.Message); }
    }

    async Task<string> Answers(Tab tab)
    {
        try { return _pages.CoreOf(tab) is { } core ? await core.ExecuteScriptAsync("document.title").AsTask().WaitAsync(TimeSpan.FromSeconds(2)) : "no page"; }
        catch (Exception e) { return e.GetType().Name; }
    }

    /// With DUNGAW_DEBUG_BOOKMARKS set: the bookmarks panel's rows changed one at a time.
    /// Use a throwaway profile (DUNGAW_PROFILE): it adds sixty bookmarks and changes some.
    internal async void CheckBookmarks()
    {
        await Task.Delay(4000);
        for (int i = 0; i < 60; i++)
            if (_state.Bookmarks.Find($"https://example.com/check/{i}") is null)
                _state.Bookmarks.Toggle($"https://example.com/check/{i}", $"Check {i}", DateTime.UtcNow.AddMinutes(-i));
        OpenBookmarks();
        await BookmarksView.CheckRowsAsync();
        App.Debug("bookmarks: done");
    }

    /// With DUNGAW_DEBUG_SWITCH set: eight tabs open, and debug.log says how long the window's
    /// thread is held by going from one to another, opening one and closing one.
    internal async void CheckSwitching()
    {
        await Task.Delay(5000);
        CloseOverlays();
        for (int i = 0; i < 8; i++)
        {
            NewTab();
            if (_tabs.Selected is { } made) Run(Go(made, "https://example.com/?" + i));
            await Task.Delay(700);
        }
        await Task.Delay(3000);
        await Time("switch", 40, i => _tabs.Select(_tabs.Normal[i * 3 % 8]));
        await Time("open", 8, _ => _tabs.Add(new Tab("https://example.com/?new")));
        await Time("close", 8, _ => _tabs.Close(_tabs.Normal[^1]));
        await Time("new blank tab", 6, i => { if (i % 2 == 0) NewTab(); else _tabs.Close(_tabs.Selected!); });
        await Time("fold", 6, _ => ToggleFold());
        // A space made while the side is folded away has no button yet: nothing should keep looking for it.
        if (!_state.Settings.SidebarFolded) ToggleFold();
        await Task.Delay(1500);
        for (int round = 0; round < 2; round++)
        {
            var before = Environment.CpuUsage.TotalTime;
            await Task.Delay(3000);
            App.Debug($"switching: {(round == 0 ? "folded" : "folded, and a space added")}: {(Environment.CpuUsage.TotalTime - before).TotalMilliseconds / 30:0.0}% of a core");
            if (round == 0) { _spaces.Add(new Space { Name = "Check" }); await Task.Delay(500); }
        }
        App.Debug("switching: done");

        async Task Time(string what, int times, Action<int> act)
        {
            var held = new List<double>();
            var laid = new List<double>();
            var shown = new List<double>();
            for (int i = 0; i < times; i++)
            {
                long from = System.Diagnostics.Stopwatch.GetTimestamp();
                double Since() => System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds;
                act(i);
                held.Add(Since());
                Root.UpdateLayout();
                laid.Add(Since());
                // The end of the layout and drawing it leads to.
                var drawn = new TaskCompletionSource();
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => drawn.TrySetResult());
                await drawn.Task;
                shown.Add(Since());
                await Task.Delay(350);
            }
            held.Sort(); laid.Sort(); shown.Sort();
            App.Debug($"switching: {what}: held {held[held.Count / 2]:0.0} ms (worst {held[^1]:0.0}), laid out {laid[laid.Count / 2]:0.0} ms, settled {shown[shown.Count / 2]:0.0} ms (worst {shown[^1]:0.0})");
        }
    }
}
