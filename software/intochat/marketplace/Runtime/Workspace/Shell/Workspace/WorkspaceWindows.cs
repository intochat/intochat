using IntoChat.Sdk.UI.Host.Protocol.Workspace;
namespace IntoChat.Software.Marketplace.Runtime.Workspace.Shell.Workspace;

internal static class WorkspaceWindows
{
    public const int MaxWindows = 24;
    public const int MaxTabs = 8;

    public static WorkspaceWindow[] Derive(WorkspaceViewRef[] openViews, string? focusedViewId = null)
        => Reconcile([], openViews, focusedViewId);

    public static WorkspaceWindow[] Reconcile(WorkspaceWindow[] windows, WorkspaceViewRef[] openViews, string? focusedViewId = null)
    {
        var open = (openViews ?? []).Where(v => v is not null && !string.IsNullOrWhiteSpace(v.Id)).ToDictionary(view => view.Id, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var kept = (windows ?? []).Where(window => window is not null)
            .Select(window => ReconcileWindow(window, open, seen, focusedViewId))
            .Where(window => window.Tabs.Length > 0)
            .ToList();

        EvictOverflowWindows(kept, focusedViewId);
        var held = kept.SelectMany(window => window.Tabs).Select(tab => tab.Id).ToHashSet(StringComparer.Ordinal);
        var unplaced = (openViews ?? []).Where(view => view is not null && !held.Contains(view.Id)).ToList();
        return Place(kept, unplaced, focusedViewId);
    }

    private static WorkspaceWindow ReconcileWindow(
        WorkspaceWindow window, Dictionary<string, WorkspaceViewRef> open, HashSet<string> seen, string? focusedViewId)
    {
        var validTabs = (window.Tabs ?? []).Where(tab => tab is not null && open.ContainsKey(tab.Id) && seen.Add(tab.Id)).Select(tab => open[tab.Id]).ToList();
        while (validTabs.Count > MaxTabs)
        {
            var evictIdx = validTabs.FindIndex(t => t.Id != focusedViewId && t.Id != window.ActiveTabId);
            if (evictIdx < 0) { evictIdx = validTabs.FindIndex(t => t.Id != focusedViewId); }
            validTabs.RemoveAt(evictIdx >= 0 ? evictIdx : 0);
        }

        var nextActive = validTabs.Any(tab => tab.Id == focusedViewId)
            ? focusedViewId!
            : (validTabs.Any(tab => tab.Id == window.ActiveTabId) ? window.ActiveTabId : (validTabs.Count > 0 ? validTabs[^1].Id : string.Empty));
        return window with { Tabs = [.. validTabs], ActiveTabId = nextActive };
    }

    private static void EvictOverflowWindows(List<WorkspaceWindow> kept, string? focusedViewId)
    {
        while (kept.Count > MaxWindows)
        {
            var evictIdx = kept.FindIndex(w => !w.Tabs.Any(t => t.Id == focusedViewId));
            kept.RemoveAt(evictIdx >= 0 ? evictIdx : 0);
        }
    }

    private static WorkspaceWindow[] Place(List<WorkspaceWindow> windows, List<WorkspaceViewRef> views, string? focusedViewId)
    {
        var ids = windows.Select(window => window.Id).ToHashSet(StringComparer.Ordinal);
        var next = 1;
        foreach (var view in views)
        {
            if (windows.Count < MaxWindows)
            {
                while (!ids.Add("w-" + next)) { next++; }
                windows.Add(new("w-" + next, [view], view.Id));
                continue;
            }
            PlaceInFullGrid(windows, view, focusedViewId);
        }
        return [.. windows];
    }

    private static void PlaceInFullGrid(List<WorkspaceWindow> windows, WorkspaceViewRef view, string? focusedViewId)
    {
        var at = windows.FindIndex(window => window.Tabs.Length < MaxTabs);
        if (at >= 0)
        {
            var targetWin = windows[at];
            windows[at] = targetWin with { Tabs = [.. targetWin.Tabs, view], ActiveTabId = view.Id == focusedViewId ? view.Id : targetWin.ActiveTabId };
            return;
        }

        var unfocusedWinIdx = windows.FindIndex(w => !w.Tabs.Any(t => t.Id == focusedViewId));
        if (unfocusedWinIdx < 0) { unfocusedWinIdx = 0; }
        var win = windows[unfocusedWinIdx];
        var evictTabIdx = Array.FindIndex(win.Tabs, t => t.Id != focusedViewId && t.Id != win.ActiveTabId);
        if (evictTabIdx < 0) { evictTabIdx = Array.FindIndex(win.Tabs, t => t.Id != focusedViewId); }
        if (evictTabIdx < 0) { evictTabIdx = 0; }

        var nextTabs = win.Tabs.Where((_, i) => i != evictTabIdx).Append(view).ToArray();
        var nextWinActive = view.Id == focusedViewId ? view.Id : (nextTabs.Any(t => t.Id == win.ActiveTabId) ? win.ActiveTabId : view.Id);
        windows[unfocusedWinIdx] = win with { Tabs = nextTabs, ActiveTabId = nextWinActive };
    }
}
