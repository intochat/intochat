using IntoChat.Sdk.UI.Host.Protocol.Workspace;
using System.Text.RegularExpressions;
using IntoChat.Sdk.Sandbox.Primitives;
using IntoChat.Sdk.Storage;
using AppRef = IntoChat.Sdk.Sandbox.Primitives.AppRef;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Shell.Workspace;

internal sealed partial class WorkspaceNeuron
{
    private static void CheckWindows(WorkspaceWindow[] windows, WorkspaceViewRef[] openViews)
    {
        if (windows.Length > WorkspaceWindows.MaxWindows || windows.Any(window => window is null || window.Tabs is null || window.Tabs.Length is 0 or > WorkspaceWindows.MaxTabs
            || window.Id is null || !WindowId().IsMatch(window.Id) || window.Tabs.Any(tab => tab is null) || !window.Tabs.Any(tab => tab.Id == window.ActiveTabId)))
        {
            throw new ArgumentException($"Provide at most {WorkspaceWindows.MaxWindows} windows, each with an id, 1 to {WorkspaceWindows.MaxTabs} tabs and an active tab among them.");
        }
        if (windows.Select(window => window.Id).Distinct(StringComparer.Ordinal).Count() != windows.Length) { throw new ArgumentException("Window ids are unique."); }
        var tabs = windows.SelectMany(window => window.Tabs).ToArray();
        var open = openViews.ToDictionary(view => view.Id, StringComparer.Ordinal);
        if (tabs.Select(tab => tab.Id).Distinct(StringComparer.Ordinal).Count() != tabs.Length || tabs.Length != open.Count
            || tabs.Any(tab => !open.TryGetValue(tab.Id, out var view) || view != tab))
        {
            throw new ArgumentException("Each open view is exactly one tab of one window.");
        }
    }

    private void CheckFavourites(WorkspaceViewRef[] favourites)
    {
        CheckViews(favourites, allowAppOnly: true);
        if (favourites.Count(view => view.Variant.Length == 0) > 5 || favourites.Count(view => view.Variant.Length > 0) > 5)
        {
            throw new ArgumentException("Favourites hold at most 5 apps and 5 views.");
        }
    }

    private void CheckViews(WorkspaceViewRef[] views, bool allowAppOnly = false)
    {
        ArgumentNullException.ThrowIfNull(views);
        if (views.Length > 64 || views.Any(view => view is null || string.IsNullOrWhiteSpace(view.Id) || view.Id.Length > 128
            || view.Variant is null || (view.Variant.Length == 0 ? !allowAppOnly : string.IsNullOrWhiteSpace(view.Variant)) || view.Variant.Length > 64
            || view.Context is null || view.Context.Length > 1024 || string.IsNullOrWhiteSpace(view.App) || view.App.Length > 512
            || !IsApp(view.App) || view.App.Split('/').Any(part => part.Length == 0 || part is "." or ".."))
            || views.Select(view => view.Id).Distinct(StringComparer.Ordinal).Count() != views.Length)
        {
            throw new ArgumentException("Provide at most 64 uniquely identified views of apps in this brain.");
        }
    }

    private WorkspaceStorage Seed(WorkspaceStorage state) => state.Path.Length == 0
        ? state with { Path = [BrainId, AppRef.Of(Id.Brain, "ino").Key], Open = [AppRef.Of(Id.Brain, "ino").Key] } : state;

    private void RequireSameBrain()
    {
        if (this.Caller is not { } caller || caller.Brain != Id.Brain)
        {
            throw new UnauthorizedAccessException("Workspace mutations require a same-brain caller.");
        }
    }

    private string NormalizeAppKey(string appOrKey)
    {
        var trimmed = appOrKey.Trim();
        if (AppRef.TryParse(Id.Brain, trimmed, out var already)) { return already.Key; }
        if (trimmed.StartsWith("app.", StringComparison.Ordinal)) { trimmed = trimmed["app.".Length..]; }
        return AppRef.TryOf(Id.Brain, trimmed.ToLowerInvariant(), out var appRef) ? appRef.Key : trimmed;
    }

    private bool IsApp(string key) => AppRef.TryParse(Id.Brain, key, out _)
        || (UnitAlias.TryFromAddress(Id.Brain, key, out var unit) && key.StartsWith(BrainId + "/", StringComparison.Ordinal)
            && unit.Value is not ("units" or "profile" or "posts" or "main" or "confirmations"));

    private bool IsSafeOwnKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 512) { return false; }
        var segments = key.Split('/');
        if (segments.Any(segment => segment.Length == 0 || segment is "." or "..")) { return false; }
        return key.StartsWith(BrainId + "/", StringComparison.Ordinal) || key.EndsWith("/profile", StringComparison.Ordinal) || key.Contains("/posts/", StringComparison.Ordinal);
    }

    private void ValidateKey(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var segments = key.Split('/');
        if (key.Length > 512 || segments.Any(segment => segment.Length == 0 || segment is "." or "..")) { throw new ArgumentException("Provide a safe neuron key.", nameof(key)); }
        if (!key.StartsWith(BrainId + "/", StringComparison.Ordinal) && !key.EndsWith("/profile", StringComparison.Ordinal) && !key.Contains("/posts/", StringComparison.Ordinal))
        {
            throw new ArgumentException("A workspace shows its own neurons or a member profile or post.", nameof(key));
        }
    }

    private static bool IsAppPresent(WorkspaceStorage state, string app) =>
        Array.FindIndex(state.Path, key => key == app || key.StartsWith(app + "/", StringComparison.Ordinal)) > 0
        || state.Open.Contains(app, StringComparer.Ordinal)
        || (state.OpenViews ?? []).Any(v => v is not null && (v.App == app || v.App.StartsWith(app + "/", StringComparison.Ordinal)));

    private static string NewOpId(string prefix) => $"{prefix}-{Guid.NewGuid():N}";

    [GeneratedRegex("^[A-Za-z0-9_.-]{1,64}$")]
    private static partial Regex WindowId();
}
