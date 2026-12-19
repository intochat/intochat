using IntoChat.OS.Host.Primitives;
using DigitalBrain;

namespace IntoChat.OS.Modules.Flutter.Workspace;

internal static class WorkspaceWindowOps
{
    public static WorkspaceStorage ApplyShow(
        BrainId brainId, WorkspaceStorage state, string app, bool isApp, Func<string, string?> unitAlias)
    {
        var nextPath = state.Path.Length > 0 && state.Path[^1] == app ? state.Path : [.. state.Path, app];
        var nextOpen = isApp && !state.Open.Contains(app, StringComparer.Ordinal) ? [.. state.Open, app] : state.Open;
        var openViews = state.OpenViews ?? [];
        var focusedViewId = state.FocusedViewId;
        var windows = state.Windows ?? [];

        if (isApp)
        {
            (openViews, windows, focusedViewId) = OpenOrFocusAppView(brainId, state.BrainIdOrFallback(brainId.Value), openViews, windows, focusedViewId, app, unitAlias);
        }

        return state with { Path = nextPath, Open = nextOpen, OpenViews = openViews, Windows = windows, FocusedViewId = focusedViewId };
    }

    public static WorkspaceStorage ApplyClose(WorkspaceStorage state, string app)
    {
        var at = Array.FindIndex(state.Path, key => key == app || key.StartsWith(app + "/", StringComparison.Ordinal));
        var nextOpen = state.Open.Where(key => key != app).ToArray();
        var nextPath = at > 0 ? state.Path[..at] : state.Path;
        var nextOpenViews = (state.OpenViews ?? [])
            .Where(v => v is not null && v.App != app && !v.App.StartsWith(app + "/", StringComparison.Ordinal)).ToArray();
        var nextWindows = WorkspaceWindows.Reconcile(state.Windows ?? [], nextOpenViews, state.FocusedViewId);
        var nextFocusedViewId = nextOpenViews.Any(v => v.Id == state.FocusedViewId)
            ? state.FocusedViewId
            : (nextWindows.LastOrDefault()?.ActiveTabId ?? nextOpenViews.LastOrDefault()?.Id);
        return state with { Open = nextOpen, Path = nextPath, OpenViews = nextOpenViews, Windows = nextWindows, FocusedViewId = nextFocusedViewId };
    }

    public static WorkspaceStorage ApplyFocusWindow(WorkspaceStorage state, string cleanId)
    {
        var openViews = state.OpenViews ?? [];
        var windows = state.Windows is null or [] ? WorkspaceWindows.Derive(openViews, state.FocusedViewId) : state.Windows;
        var match = windows.FirstOrDefault(w => string.Equals(w.Id, cleanId, StringComparison.Ordinal))
            ?? windows.FirstOrDefault(w => w.Tabs.Any(t => string.Equals(t.Id, cleanId, StringComparison.Ordinal)));
        if (match is null || string.Equals(state.FocusedViewId, match.ActiveTabId, StringComparison.Ordinal)) { return state; }
        return state with { FocusedViewId = match.ActiveTabId, Windows = WorkspaceWindows.Reconcile(windows, openViews, match.ActiveTabId) };
    }

    public static WorkspaceStorage ApplyCloseWindow(WorkspaceStorage state, string clean)
    {
        var openViews = state.OpenViews ?? [];
        var windows = state.Windows is null or [] ? WorkspaceWindows.Derive(openViews, state.FocusedViewId) : state.Windows;
        var removedViewIds = ResolveRemovedViewIds(windows, clean);
        if (removedViewIds is null) { return state; }

        var nextOpenViews = openViews.Where(v => !removedViewIds.Contains(v.Id)).ToArray();
        if (nextOpenViews.Length == openViews.Length) { return state; }
        var remainingApps = nextOpenViews.Select(static v => v.App).ToHashSet(StringComparer.Ordinal);
        var nextOpen = state.Open.Where(remainingApps.Contains).ToArray();
        var nextWindows = WorkspaceWindows.Reconcile(windows, nextOpenViews, state.FocusedViewId);
        var nextFocus = nextOpenViews.Any(v => v.Id == state.FocusedViewId)
            ? state.FocusedViewId
            : (nextWindows.LastOrDefault()?.ActiveTabId ?? nextOpenViews.LastOrDefault()?.Id);
        return state with { Open = nextOpen, OpenViews = nextOpenViews, Windows = nextWindows, FocusedViewId = nextFocus };
    }

    public static WorkspaceStorage ApplySelectTab(WorkspaceStorage state, string windowId, int tabIndex)
    {
        var openViews = state.OpenViews ?? [];
        var windows = state.Windows is null or [] ? WorkspaceWindows.Derive(openViews, state.FocusedViewId) : state.Windows;
        var idx = Array.FindIndex(windows, w => string.Equals(w.Id, windowId.Trim(), StringComparison.Ordinal));
        if (idx < 0 || tabIndex < 0 || tabIndex >= windows[idx].Tabs.Length) { return state; }
        var selectedTab = windows[idx].Tabs[tabIndex];
        var updatedWindows = windows.ToArray();
        updatedWindows[idx] = updatedWindows[idx] with { ActiveTabId = selectedTab.Id };
        return state with { Windows = updatedWindows, FocusedViewId = selectedTab.Id };
    }

    public static WorkspaceStorage ApplyNewTab(BrainId brainId, WorkspaceStorage state, string? windowId, string normalizedApp)
    {
        var openViews = state.OpenViews ?? [];
        if (openViews.Length >= 64) { return state; }
        var windows = state.Windows is null or [] ? WorkspaceWindows.Derive(openViews, state.FocusedViewId) : state.Windows;
        var appName = AppRef.TryParse(brainId, normalizedApp, out var appRef) ? appRef.Name : "app";
        var viewId = AllocateUniqueViewId(openViews, appName);
        var newView = new WorkspaceViewRef(viewId, normalizedApp, "full", string.Empty);
        var nextViews = (WorkspaceViewRef[])[.. openViews, newView];
        var nextWindows = PlaceNewTab(windows, nextViews, windowId, newView);
        var nextOpen = state.Open.Contains(normalizedApp, StringComparer.Ordinal) ? state.Open : [.. state.Open, normalizedApp];
        return state with { Open = nextOpen, OpenViews = nextViews, Windows = nextWindows, FocusedViewId = newView.Id };
    }

    public static WorkspaceStorage ApplySetPinned(WorkspaceStorage state, string shortId, string normalizedApp, bool pinned)
    {
        var currentPins = state.Pins ?? [];
        if (pinned)
        {
            if (currentPins.Any(p => string.Equals(p.Id, shortId, StringComparison.OrdinalIgnoreCase) || string.Equals(p.App, normalizedApp, StringComparison.OrdinalIgnoreCase)))
            {
                return state;
            }
            return state with { Pins = [.. currentPins, new WorkspaceViewRef(shortId, normalizedApp, "full", string.Empty)] };
        }
        var nextPins = currentPins.Where(p => !string.Equals(p.Id, shortId, StringComparison.OrdinalIgnoreCase) && !string.Equals(p.App, normalizedApp, StringComparison.OrdinalIgnoreCase)).ToArray();
        return nextPins.Length == currentPins.Length ? state : state with { Pins = nextPins };
    }

    public static WorkspaceStorage ApplyToggleFavourite(WorkspaceStorage state, string windowId)
    {
        var openViews = state.OpenViews ?? [];
        var windows = state.Windows is null or [] ? WorkspaceWindows.Derive(openViews, state.FocusedViewId) : state.Windows;
        var win = windows.FirstOrDefault(w => string.Equals(w.Id, windowId.Trim(), StringComparison.Ordinal));
        var activeTab = win?.Tabs.FirstOrDefault(t => t.Id == win.ActiveTabId) ?? win?.Tabs.FirstOrDefault();
        if (activeTab is null) { return state; }
        var favs = state.Favourites ?? [];
        var exists = favs.Any(f => string.Equals(f.App, activeTab.App, StringComparison.OrdinalIgnoreCase));
        var nextFavs = exists
            ? favs.Where(f => !string.Equals(f.App, activeTab.App, StringComparison.OrdinalIgnoreCase)).ToArray()
            : (favs.Count(static f => f.Variant.Length > 0) < 5 ? [.. favs, activeTab] : favs);
        return ReferenceEquals(nextFavs, favs) ? state : state with { Favourites = nextFavs };
    }

    private static (WorkspaceViewRef[] OpenViews, WorkspaceWindow[] Windows, string? FocusedViewId) OpenOrFocusAppView(
        BrainId brainId, string brainStr, WorkspaceViewRef[] openViews, WorkspaceWindow[] windows, string? focusedViewId,
        string app, Func<string, string?> unitAlias)
    {
        var existing = openViews.FirstOrDefault(v => v.App == app
            || (AppRef.TryParse(brainId, v.App, out var existingRef) && existingRef.Name == app)
            || (AppRef.TryOf(brainId, app, out var matched) && v.App == matched.Key));
        if (existing is not null)
        {
            return (openViews, WorkspaceWindows.Reconcile(windows, openViews, existing.Id), existing.Id);
        }

        var appName = AppRef.TryParse(brainId, app, out var appRef) ? appRef.Name : (unitAlias(app) ?? app);
        var viewId = AllocateUniqueViewId(openViews, appName);
        var newView = new WorkspaceViewRef(viewId, app, "full", string.Empty);
        var currentViews = openViews.ToList();
        if (currentViews.Count >= 64)
        {
            var evictIdx = currentViews.FindIndex(v => v.Id != focusedViewId);
            if (evictIdx >= 0) { currentViews.RemoveAt(evictIdx); }
        }
        currentViews.Add(newView);
        openViews = [.. currentViews];
        return (openViews, WorkspaceWindows.Reconcile(windows, openViews, newView.Id), newView.Id);
    }

    private static string AllocateUniqueViewId(WorkspaceViewRef[] openViews, string appName)
    {
        var viewId = appName;
        var taken = openViews.Select(static v => v.Id).ToHashSet(StringComparer.Ordinal);
        for (var n = 2; !taken.Add(viewId); n++) { viewId = $"{appName}-{n}"; }
        return viewId;
    }

    private static HashSet<string>? ResolveRemovedViewIds(WorkspaceWindow[] windows, string clean)
    {
        var slash = clean.IndexOf('/', StringComparison.Ordinal);
        if (slash > 0 && int.TryParse(clean[(slash + 1)..], out var tabIdx))
        {
            var win = windows.FirstOrDefault(w => string.Equals(w.Id, clean[..slash], StringComparison.Ordinal));
            if (win is null || tabIdx < 0 || tabIdx >= win.Tabs.Length) { return null; }
            return [win.Tabs[tabIdx].Id];
        }
        var targetWin = windows.FirstOrDefault(w => string.Equals(w.Id, clean, StringComparison.Ordinal));
        return targetWin is not null ? targetWin.Tabs.Select(static t => t.Id).ToHashSet(StringComparer.Ordinal) : [clean];
    }

    private static WorkspaceWindow[] PlaceNewTab(
        WorkspaceWindow[] windows, WorkspaceViewRef[] nextViews, string? windowId, WorkspaceViewRef newView)
    {
        var targetIdx = !string.IsNullOrWhiteSpace(windowId)
            ? Array.FindIndex(windows, w => string.Equals(w.Id, windowId.Trim(), StringComparison.Ordinal))
            : -1;
        if (targetIdx >= 0 && windows[targetIdx].Tabs.Length < 8)
        {
            var copy = windows.ToArray();
            copy[targetIdx] = copy[targetIdx] with { Tabs = [.. copy[targetIdx].Tabs, newView], ActiveTabId = newView.Id };
            return copy;
        }
        return WorkspaceWindows.Reconcile(windows, nextViews, newView.Id);
    }

    private static string BrainIdOrFallback(this WorkspaceStorage state, string fallback)
        => state.Path.Length > 0 ? state.Path[0] : fallback;
}
