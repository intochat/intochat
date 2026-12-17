using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DigitalBrain;
using DigitalBrain.Capabilities;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.State;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Workspace.Signals;
using IntoChat.OS.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using IntoChat.OS.Host.Configuration;

namespace IntoChat.OS.Modules.Flutter.Workspace;

[Neuron("ui.workspace", State = "workspace")]
internal sealed partial class WorkspaceNeuron(ILogger<WorkspaceNeuron> logger, INeuronProxies? proxies = null)
    : UiNeuron<WorkspaceStorage>, IWorkspace
{
    // The brain's one workspace, keyed {brain}/main (R4-19); its signals and paths name the brain.
    private string BrainId => Id.Brain.Value;

    // False when the operation was already applied: a replay changes nothing and announces nothing.
    private async Task<bool> Commit(string operationId, long expectedRevision, Func<WorkspaceStorage, WorkspaceStorage> change, Func<WorkspaceStorage, DigitalBrain.Signal> changed)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operationId);
        if (Snapshot.Operations.Contains(operationId, StringComparer.Ordinal)) { return false; }
        if (expectedRevision != Snapshot.Revision)
        { throw new RevisionConflictException($"Expected revision {expectedRevision}; current revision is {Snapshot.Revision}.", Snapshot.Revision); }
        var next = change(Snapshot).Advanced(operationId);
        await Save(next, changed(next));
        return true;
    }

    public async Task<WorkspaceState> Apply(WorkspaceUpdate next, string operationId, long expectedRevision)
    {
        if (!await ShippedCaller("desktop"))
        { throw new UnauthorizedAccessException("Only the shipped desktop app may apply navigation state."); }
        ArgumentNullException.ThrowIfNull(next);
        ArgumentException.ThrowIfNullOrWhiteSpace(operationId);
        if (operationId.Length > 256) { throw new ArgumentException("An operation id has at most 256 characters."); }
        CheckViews(next.OpenViews);
        CheckViews(next.Pins);
        if (next.FocusedViewId is { } focus && !next.OpenViews.Any(view => view.Id == focus))
        { throw new ArgumentException("Focus must name an open view."); }
        if (next.Windows is { } windows) { CheckWindows(windows, next.OpenViews); }
        if (next.Favourites is { } favourites) { CheckFavourites(favourites); }
        var digest = Convert.ToHexString(SHA256.HashData(DigitalBrain.Invocation.RuntimeProtocol.SerializeToUtf8Bytes(next, typeof(WorkspaceUpdate))));
        var receipt = Snapshot.Receipts.FirstOrDefault(item => item.Id == operationId);
        if (receipt is not null)
        {
            if (receipt.Digest != digest) { throw new ArgumentException("An operation id cannot be reused for another update."); }
            return await Read();
        }
        await Commit(operationId, expectedRevision, state =>
        {
            var openViews = next.OpenViews;
            var focusedViewId = next.FocusedViewId;
            var windows = next.Windows ?? WorkspaceWindows.Reconcile(
                state.Windows is null or [] ? WorkspaceWindows.Derive(state.OpenViews ?? [], focusedViewId) : state.Windows, openViews, focusedViewId);
            if (focusedViewId is null && openViews.Length > 0)
            {
                focusedViewId = windows.FirstOrDefault(w => w.Tabs.Length > 0)?.ActiveTabId ?? openViews[0].Id;
            }
            return state with
            {
                OpenViews = openViews,
                FocusedViewId = focusedViewId,
                Pins = next.Pins,
                Windows = windows,
                Favourites = next.Favourites ?? state.Favourites ?? [],
                Path = [BrainId],
                Open = [],
                Receipts = [.. state.Receipts.TakeLast(63), new WorkspaceReceipt(operationId, digest)],
            };
        }, state => new WorkspaceChanged(BrainId, state.Revision));
        return await Read();
    }

    // The caller is one of the named apps of this brain (either calling directly as that app or
    // hopping from its hosted screen neuron), and that app is the one the OS ships, not one that
    // merely bears its name. Foreign app callers cannot escalate through a screen hop.
    private async Task<bool> ShippedCaller(params string[] names)
    {
        var contextCaller = Context.Caller;
        string? matchedName = null;

        if (DigitalBrain.Access.CallerRules.IsApp(contextCaller, out var callerAppKey)
            && contextCaller!.Brain == Id.Brain)
        {
            matchedName = names.FirstOrDefault(name => callerAppKey == IntoChat.OS.Host.Primitives.AppRef.Of(Id.Brain, name).Key);
        }
        else if (contextCaller is { Inside: true, Via: { } via }
            && via.Brain == Id.Brain
            && contextCaller.Brain == Id.Brain
            && !DigitalBrain.Access.CallerRules.IsApp(contextCaller, out _))
        {
            matchedName = names.FirstOrDefault(name => via == IntoChat.OS.Host.Primitives.AppRef.Of(Id.Brain, name).ScreenNeuron);
        }

        if (matchedName is null) { return false; }

        var appKey = IntoChat.OS.Host.Primitives.AppRef.Of(Id.Brain, matchedName).Key;
        return ShippedApps.Is(await (proxies is not null ? proxies.Get<IApp>(appKey) : Brain.Get<IApp>(DigitalBrain.Contracts.PlainNeuronContracts.IdOf(typeof(IApp), appKey))).Read(), matchedName);
    }

    [GeneratedRegex("^[A-Za-z0-9_.-]{1,64}$")]
    private static partial Regex WindowId();

    private static void CheckWindows(WorkspaceWindow[] windows, WorkspaceViewRef[] openViews)
    {
        if (windows.Length > 8 || windows.Any(window => window is null || window.Tabs is null || window.Tabs.Length is 0 or > 8
            || window.Id is null || !WindowId().IsMatch(window.Id) || window.Tabs.Any(tab => tab is null)
            || !window.Tabs.Any(tab => tab.Id == window.ActiveTabId)))
        { throw new ArgumentException("Provide at most 8 windows, each with an id, 1 to 8 tabs and an active tab among them."); }
        if (windows.Select(window => window.Id).Distinct(StringComparer.Ordinal).Count() != windows.Length)
        { throw new ArgumentException("Window ids are unique."); }
        var tabs = windows.SelectMany(window => window.Tabs).ToArray();
        var open = openViews.ToDictionary(view => view.Id, StringComparer.Ordinal);
        // Each tab is its open view exactly (app, variant and context too), so a tab cannot bypass CheckViews.
        if (tabs.Select(tab => tab.Id).Distinct(StringComparer.Ordinal).Count() != tabs.Length || tabs.Length != open.Count
            || tabs.Any(tab => !open.TryGetValue(tab.Id, out var view) || view != tab))
        { throw new ArgumentException("Each open view is exactly one tab of one window."); }
    }

    private void CheckFavourites(WorkspaceViewRef[] favourites)
    {
        CheckViews(favourites, allowAppOnly: true);
        if (favourites.Count(view => view.Variant.Length == 0) > 5 || favourites.Count(view => view.Variant.Length > 0) > 5)
        { throw new ArgumentException("Favourites hold at most 5 apps and 5 views."); }
    }

    private void CheckViews(WorkspaceViewRef[] views, bool allowAppOnly = false)
    {
        ArgumentNullException.ThrowIfNull(views);
        if (views.Length > 64 || views.Any(view => view is null || string.IsNullOrWhiteSpace(view.Id) || view.Id.Length > 128
            || view.Variant is null || (view.Variant.Length == 0 ? !allowAppOnly : string.IsNullOrWhiteSpace(view.Variant)) || view.Variant.Length > 64 || view.Context is null || view.Context.Length > 1024
            || string.IsNullOrWhiteSpace(view.App) || view.App.Length > 512 || !IsApp(view.App)
            || view.App.Split('/').Any(part => part.Length == 0 || part is "." or ".."))
            || views.Select(view => view.Id).Distinct(StringComparer.Ordinal).Count() != views.Length)
        { throw new ArgumentException("Provide at most 64 uniquely identified views of apps in this brain."); }
    }
    private WorkspaceStorage Seed(WorkspaceStorage state) => state.Path.Length == 0
        ? state with { Path = [BrainId, IntoChat.OS.Host.Primitives.AppRef.Of(Id.Brain, "ino").Key], Open = [IntoChat.OS.Host.Primitives.AppRef.Of(Id.Brain, "ino").Key] } : state;

    public Task<WorkspaceState> Show(string app, string operationId, long expectedRevision)
    {
        ValidateKey(app);
        return Change(operationId, expectedRevision, state =>
        {
            var nextPath = state.Path.Length > 0 && state.Path[^1] == app ? state.Path : [.. state.Path, app];
            var nextOpen = IsApp(app) && !state.Open.Contains(app, StringComparer.Ordinal) ? [.. state.Open, app] : state.Open;
            var openViews = state.OpenViews ?? [];
            var focusedViewId = state.FocusedViewId;
            var windows = state.Windows ?? [];

            if (IsApp(app))
            {
                var existing = openViews.FirstOrDefault(v => v.App == app
                    || (IntoChat.OS.Host.Primitives.AppRef.TryParse(Id.Brain, v.App, out var existingRef) && existingRef.Name == app)
                    || (IntoChat.OS.Host.Primitives.AppRef.TryOf(Id.Brain, app, out var matched) && v.App == matched.Key));
                if (existing is not null)
                {
                    focusedViewId = existing.Id;
                    windows = WorkspaceWindows.Reconcile(windows, openViews, focusedViewId);
                }
                else
                {
                    var appName = IntoChat.OS.Host.Primitives.AppRef.TryParse(Id.Brain, app, out var appRef)
                        ? appRef.Name
                        : (AppUiEndpoints.UnitAlias(BrainId, app) ?? app);
                    var viewId = appName;
                    var takenIds = openViews.Select(v => v.Id).ToHashSet(StringComparer.Ordinal);
                    for (var n = 2; !takenIds.Add(viewId); n++) { viewId = $"{appName}-{n}"; }
                    var newView = new WorkspaceViewRef(viewId, app, "full", string.Empty);

                    var currentViews = openViews.ToList();
                    if (currentViews.Count >= 64)
                    {
                        var evictIdx = currentViews.FindIndex(v => v.Id != focusedViewId);
                        if (evictIdx >= 0) { currentViews.RemoveAt(evictIdx); }
                    }
                    currentViews.Add(newView);
                    openViews = [.. currentViews];
                    focusedViewId = newView.Id;
                    windows = WorkspaceWindows.Reconcile(windows, openViews, focusedViewId);
                }
            }

            return state with
            {
                Path = nextPath,
                Open = nextOpen,
                OpenViews = openViews,
                Windows = windows,
                FocusedViewId = focusedViewId,
            };
        });
    }

    public Task<WorkspaceState> Back(string operationId, long expectedRevision)
        => Change(operationId, expectedRevision, state => state with { Path = state.Path.Length > 1 ? state.Path[..^1] : state.Path });

    public Task<WorkspaceState> Home(string operationId, long expectedRevision)
        => Change(operationId, expectedRevision, state => state with { Path = [BrainId] });

    public async Task<WorkspaceState> Close(string app, string operationId, long expectedRevision)
    {
        ValidateKey(app);
        ArgumentException.ThrowIfNullOrWhiteSpace(operationId);
        if (operationId.Length > 256) { throw new ArgumentException("An operation id has at most 256 characters.", nameof(operationId)); }
        if (!IsAppPresent(Seed(Snapshot), app))
        {
            return await Read();
        }
        return await Change(operationId, expectedRevision, state =>
        {
            var at = Array.FindIndex(state.Path, key => key == app || key.StartsWith(app + "/", StringComparison.Ordinal));
            var nextOpen = state.Open.Where(key => key != app).ToArray();
            var nextPath = at > 0 ? state.Path[..at] : state.Path;

            var nextOpenViews = (state.OpenViews ?? [])
                .Where(v => v is not null && v.App != app && !v.App.StartsWith(app + "/", StringComparison.Ordinal))
                .ToArray();
            var nextWindows = WorkspaceWindows.Reconcile(state.Windows ?? [], nextOpenViews, state.FocusedViewId);
            var nextFocusedViewId = nextOpenViews.Any(v => v.Id == state.FocusedViewId)
                ? state.FocusedViewId
                : (nextWindows.LastOrDefault()?.ActiveTabId ?? nextOpenViews.LastOrDefault()?.Id);

            return state with
            {
                Open = nextOpen,
                Path = nextPath,
                OpenViews = nextOpenViews,
                Windows = nextWindows,
                FocusedViewId = nextFocusedViewId,
            };
        });
    }

    private static bool IsAppPresent(WorkspaceStorage state, string app) =>
        Array.FindIndex(state.Path, key => key == app || key.StartsWith(app + "/", StringComparison.Ordinal)) > 0
        || state.Open.Contains(app, StringComparer.Ordinal)
        || (state.OpenViews ?? []).Any(v => v is not null && (v.App == app || v.App.StartsWith(app + "/", StringComparison.Ordinal)));

    public async Task<WorkspaceState> OpenWindow(string appId)
    {
        RequireSameBrain();
        if (string.IsNullOrWhiteSpace(appId))
        {
            return await Read();
        }
        var normalized = NormalizeAppKey(appId);
        if (!IsSafeOwnKey(normalized) || !IsApp(normalized))
        {
            return await Read();
        }
        var bareName = IntoChat.OS.Host.Primitives.AppRef.TryParse(Id.Brain, normalized, out var parsedRef)
            ? parsedRef.Name
            : appId.Trim().ToLowerInvariant();
        if (IntoChat.OS.Modules.ArtCraft.ArtCraftCatalog.TryGet(bareName, out var studio) && proxies is not null)
        {
            try
            {
                var studioScreenId = new NeuronId(Id.Brain, "app.creative-studio", "default");
                var args = JsonSerializer.SerializeToElement(new Dictionary<string, string> { ["studioId"] = studio.Id }, IntoChat.OS.Modules.Apps.WorkspacePascalJsonContext.Default.DictionaryStringString);
                var screen = proxies.Get<DigitalBrain.IScreen>(studioScreenId);
                await screen.Dispatch(new DigitalBrain.UI.Command(".", "creative-studio.switch-studio", args));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "CreativeStudio switch-studio skipped for '{StudioId}'.", studio.Id);
            }
        }
        return await Show(normalized, NewOpId("open"), Snapshot.Revision);
    }

    public Task<WorkspaceState> FocusWindow(string windowId)
    {
        RequireSameBrain();
        if (string.IsNullOrWhiteSpace(windowId))
        {
            return Read();
        }
        var cleanId = windowId.Trim();
        return MutateCurrentAsync("focus", state =>
        {
            var openViews = state.OpenViews ?? [];
            var windows = state.Windows is null or [] ? WorkspaceWindows.Derive(openViews, state.FocusedViewId) : state.Windows;
            var match = windows.FirstOrDefault(w => string.Equals(w.Id, cleanId, StringComparison.Ordinal))
                ?? windows.FirstOrDefault(w => w.Tabs.Any(t => string.Equals(t.Id, cleanId, StringComparison.Ordinal)));
            if (match is null) { return state; }
            var focused = match.ActiveTabId;
            if (string.Equals(state.FocusedViewId, focused, StringComparison.Ordinal))
            {
                return state;
            }
            return state with
            {
                FocusedViewId = focused,
                Windows = WorkspaceWindows.Reconcile(windows, openViews, focused),
            };
        });
    }

    public Task<WorkspaceState> CloseWindow(string target)
    {
        RequireSameBrain();
        if (string.IsNullOrWhiteSpace(target))
        {
            return Read();
        }
        var clean = target.Trim();
        return MutateCurrentAsync("close-win", state =>
        {
            var openViews = state.OpenViews ?? [];
            var windows = state.Windows is null or [] ? WorkspaceWindows.Derive(openViews, state.FocusedViewId) : state.Windows;
            var slash = clean.IndexOf('/', StringComparison.Ordinal);
            HashSet<string> removedViewIds;
            if (slash > 0 && int.TryParse(clean[(slash + 1)..], out var tabIdx))
            {
                var winId = clean[..slash];
                var win = windows.FirstOrDefault(w => string.Equals(w.Id, winId, StringComparison.Ordinal));
                if (win is null || tabIdx < 0 || tabIdx >= win.Tabs.Length) { return state; }
                removedViewIds = [win.Tabs[tabIdx].Id];
            }
            else
            {
                var win = windows.FirstOrDefault(w => string.Equals(w.Id, clean, StringComparison.Ordinal));
                removedViewIds = win is not null
                    ? win.Tabs.Select(static t => t.Id).ToHashSet(StringComparer.Ordinal)
                    : [clean];
            }

            var nextOpenViews = openViews.Where(v => !removedViewIds.Contains(v.Id)).ToArray();
            if (nextOpenViews.Length == openViews.Length) { return state; }
            var remainingApps = nextOpenViews.Select(static v => v.App).ToHashSet(StringComparer.Ordinal);
            var nextOpen = state.Open.Where(remainingApps.Contains).ToArray();
            var nextWindows = WorkspaceWindows.Reconcile(windows, nextOpenViews, state.FocusedViewId);
            var nextFocus = nextOpenViews.Any(v => v.Id == state.FocusedViewId)
                ? state.FocusedViewId
                : (nextWindows.LastOrDefault()?.ActiveTabId ?? nextOpenViews.LastOrDefault()?.Id);
            return state with
            {
                Open = nextOpen,
                OpenViews = nextOpenViews,
                Windows = nextWindows,
                FocusedViewId = nextFocus,
            };
        });
    }

    public Task<WorkspaceState> SelectTab(string windowId, int tabIndex)
    {
        RequireSameBrain();
        if (string.IsNullOrWhiteSpace(windowId))
        {
            return Read();
        }
        return MutateCurrentAsync("tab", state =>
        {
            var openViews = state.OpenViews ?? [];
            var windows = state.Windows is null or [] ? WorkspaceWindows.Derive(openViews, state.FocusedViewId) : state.Windows;
            var idx = Array.FindIndex(windows, w => string.Equals(w.Id, windowId.Trim(), StringComparison.Ordinal));
            if (idx < 0 || tabIndex < 0 || tabIndex >= windows[idx].Tabs.Length) { return state; }
            var selectedTab = windows[idx].Tabs[tabIndex];
            var updatedWindows = windows.ToArray();
            updatedWindows[idx] = updatedWindows[idx] with { ActiveTabId = selectedTab.Id };
            return state with
            {
                Windows = updatedWindows,
                FocusedViewId = selectedTab.Id,
            };
        });
    }

    public Task<WorkspaceState> NewTab(string? windowId = null, string appId = "ino")
    {
        RequireSameBrain();
        var normalizedApp = NormalizeAppKey(string.IsNullOrWhiteSpace(appId) ? "ino" : appId);
        return MutateCurrentAsync("newtab", state =>
        {
            var openViews = state.OpenViews ?? [];
            if (openViews.Length >= 64) { return state; }
            var windows = state.Windows is null or [] ? WorkspaceWindows.Derive(openViews, state.FocusedViewId) : state.Windows;
            var appName = IntoChat.OS.Host.Primitives.AppRef.TryParse(Id.Brain, normalizedApp, out var appRef) ? appRef.Name : "app";
            var viewId = appName;
            var taken = openViews.Select(static v => v.Id).ToHashSet(StringComparer.Ordinal);
            for (var n = 2; !taken.Add(viewId); n++) { viewId = $"{appName}-{n}"; }
            var newView = new WorkspaceViewRef(viewId, normalizedApp, "full", string.Empty);
            var nextViews = (WorkspaceViewRef[])[.. openViews, newView];
            WorkspaceWindow[] nextWindows;
            var targetIdx = !string.IsNullOrWhiteSpace(windowId)
                ? Array.FindIndex(windows, w => string.Equals(w.Id, windowId.Trim(), StringComparison.Ordinal))
                : -1;
            if (targetIdx >= 0 && windows[targetIdx].Tabs.Length < 8)
            {
                var copy = windows.ToArray();
                copy[targetIdx] = copy[targetIdx] with
                {
                    Tabs = [.. copy[targetIdx].Tabs, newView],
                    ActiveTabId = newView.Id,
                };
                nextWindows = copy;
            }
            else
            {
                nextWindows = WorkspaceWindows.Reconcile(windows, nextViews, newView.Id);
            }
            var nextOpen = state.Open.Contains(normalizedApp, StringComparer.Ordinal) ? state.Open : [.. state.Open, normalizedApp];
            return state with
            {
                Open = nextOpen,
                OpenViews = nextViews,
                Windows = nextWindows,
                FocusedViewId = newView.Id,
            };
        });
    }

    public Task<WorkspaceState> SetPinned(string appId, bool pinned)
    {
        RequireSameBrain();
        if (string.IsNullOrWhiteSpace(appId))
        {
            return Read();
        }
        var normalizedApp = NormalizeAppKey(appId);
        var shortId = IntoChat.OS.Host.Primitives.AppRef.TryParse(Id.Brain, normalizedApp, out var appRef)
            ? appRef.Name
            : appId.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(shortId))
        {
            return Read();
        }
        return MutateCurrentAsync("pin", state =>
        {
            var currentPins = state.Pins ?? [];
            WorkspaceViewRef[] nextPins;
            if (pinned)
            {
                if (currentPins.Any(p => string.Equals(p.Id, shortId, StringComparison.OrdinalIgnoreCase) || string.Equals(p.App, normalizedApp, StringComparison.OrdinalIgnoreCase)))
                {
                    return state;
                }
                nextPins = [.. currentPins, new WorkspaceViewRef(shortId, normalizedApp, "full", string.Empty)];
            }
            else
            {
                nextPins = currentPins
                    .Where(p => !string.Equals(p.Id, shortId, StringComparison.OrdinalIgnoreCase) && !string.Equals(p.App, normalizedApp, StringComparison.OrdinalIgnoreCase))
                    .ToArray();
                if (nextPins.Length == currentPins.Length)
                {
                    return state;
                }
            }
            return state with { Pins = nextPins };
        });
    }

    public Task<WorkspaceState> ToggleFavourite(string windowId)
    {
        RequireSameBrain();
        if (string.IsNullOrWhiteSpace(windowId))
        {
            return Read();
        }
        return MutateCurrentAsync("fav", state =>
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
        });
    }

    private void RequireSameBrain()
    {
        if (Context.Caller is not { } caller || caller.Brain != Id.Brain)
        {
            throw new UnauthorizedAccessException("Workspace mutations require a same-brain caller.");
        }
    }

    private string NormalizeAppKey(string appOrKey)
    {
        var trimmed = appOrKey.Trim();
        if (IntoChat.OS.Host.Primitives.AppRef.TryParse(Id.Brain, trimmed, out var already))
        {
            return already.Key;
        }
        if (trimmed.StartsWith("app.", StringComparison.Ordinal))
        {
            trimmed = trimmed["app.".Length..];
        }
        return IntoChat.OS.Host.Primitives.AppRef.TryOf(Id.Brain, trimmed.ToLowerInvariant(), out var appRef)
            ? appRef.Key
            : trimmed;
    }

    private static string NewOpId(string prefix) => $"{prefix}-{Guid.NewGuid():N}";

    private async Task<WorkspaceState> MutateCurrentAsync(string prefix, Func<WorkspaceStorage, WorkspaceStorage> mutator)
    {
        var current = Seed(Snapshot);
        if (ReferenceEquals(mutator(current), current))
        {
            return await Read();
        }
        return await Change(NewOpId(prefix), Snapshot.Revision, mutator);
    }

    public Task<WorkspaceState> Read()
    {
        var state = Seed(Snapshot);
        var openViews = state.OpenViews ?? [];
        var windows = state.Windows is null or [] ? WorkspaceWindows.Derive(openViews, state.FocusedViewId) : state.Windows;
        var focusedViewId = state.FocusedViewId;
        if (focusedViewId is null && openViews.Length > 0)
        {
            focusedViewId = windows.FirstOrDefault(w => w.Tabs.Length > 0)?.ActiveTabId ?? openViews[0].Id;
        }
        return Task.FromResult(new WorkspaceState(state.Revision, state.Path, state.Open)
        {
            OpenViews = openViews,
            FocusedViewId = focusedViewId,
            Pins = state.Pins ?? [],
            Windows = windows,
            Favourites = state.Favourites ?? [],
        });
    }

    private async Task<WorkspaceState> Change(string operationId, long expectedRevision, Func<WorkspaceStorage, WorkspaceStorage> change)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operationId);
        if (operationId.Length > 256) { throw new ArgumentException("An operation id has at most 256 characters.", nameof(operationId)); }
#pragma warning disable DB0033
        await Commit(operationId, expectedRevision, state => change(Seed(state)), state => new WorkspaceChanged(BrainId, state.Revision));
#pragma warning restore DB0033
        return await Read();
    }

    private bool IsApp(string key) =>
        IntoChat.OS.Host.Primitives.AppRef.TryParse(Id.Brain, key, out _)
        || (IntoChat.OS.Host.Primitives.UnitAlias.TryFromAddress(Id.Brain, key, out var unit) && key.StartsWith(BrainId + "/", StringComparison.Ordinal)
            && unit.Value is not ("units" or "profile" or "posts" or "main" or "confirmations"));

    private bool IsSafeOwnKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 512)
        {
            return false;
        }
        var segments = key.Split('/');
        if (segments.Any(segment => segment.Length == 0 || segment is "." or ".."))
        {
            return false;
        }
        return key.StartsWith(BrainId + "/", StringComparison.Ordinal)
            || key.EndsWith("/profile", StringComparison.Ordinal)
            || key.Contains("/posts/", StringComparison.Ordinal);
    }

    private void ValidateKey(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var segments = key.Split('/');
        if (key.Length > 512 || segments.Any(segment => segment.Length == 0 || segment is "." or ".."))
        { throw new ArgumentException("Provide a safe neuron key.", nameof(key)); }
        var friend = key.EndsWith("/profile", StringComparison.Ordinal) || key.Contains("/posts/", StringComparison.Ordinal);
        if (!key.StartsWith(BrainId + "/", StringComparison.Ordinal) && !friend)
        { throw new ArgumentException("A workspace shows its own neurons or a member profile or post.", nameof(key)); }
    }
}
