using IntoChat.Software.Marketplace.Runtime.Workspace.Shell.Shared;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Host.Protocol.Workspace;
using System.Security.Cryptography;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.UI.Host.Protocol.Workspace.Signals;
using Orleans;
using Orleans.Runtime;
using AppRef = IntoChat.Sdk.Sandbox.Primitives.AppRef;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Shell.Workspace;


[GrainType("ui.workspace")]
internal sealed partial class WorkspaceNeuron(
    [PersistentState("workspace", "brain-state")] IPersistentState<WorkspaceStorage> state,
    INeuronProxies? proxies = null)
    : UiNeuron<WorkspaceStorage>(state), IWorkspace
{
    private string BrainId => Id.Brain.Value;

    public async Task<WorkspaceState> Apply(WorkspaceUpdate next, string operationId, long expectedRevision)
    {
        if (!await ShippedCaller("desktop")) { throw new UnauthorizedAccessException("Only the shipped desktop app may apply navigation state."); }
        ValidateApplyInput(next, operationId);
        var digest = Convert.ToHexString(SHA256.HashData(RuntimeProtocol.SerializeToUtf8Bytes(next, typeof(WorkspaceUpdate))));
        if (Snapshot.Receipts.FirstOrDefault(item => item.Id == operationId) is { } receipt)
        {
            if (receipt.Digest != digest) { throw new ArgumentException("An operation id cannot be reused for another update."); }
            return await Read();
        }
        await CommitAsync(operationId, expectedRevision, state => BuildAppliedStorage(state, next, operationId, digest));
        return await Read();
    }

    public Task<WorkspaceState> Show(string app, string operationId, long expectedRevision)
    {
        ValidateKey(app);
        return Change(operationId, expectedRevision, state =>
            WorkspaceWindowOps.ApplyShow(Id.Brain, state, app, IsApp(app), a => AppUiEndpoints.UnitAlias(BrainId, a)));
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
        if (!IsAppPresent(Seed(Snapshot), app)) { return await Read(); }
        return await Change(operationId, expectedRevision, state => WorkspaceWindowOps.ApplyClose(state, app));
    }

    public async Task<WorkspaceState> OpenWindow(string appId)
    {
        this.RequireSameBrain();
        if (string.IsNullOrWhiteSpace(appId)) { return await Read(); }
        var normalized = NormalizeAppKey(appId);
        return IsSafeOwnKey(normalized) && IsApp(normalized) ? await Show(normalized, NewOpId("open"), Snapshot.Revision) : await Read();
    }

    public Task<WorkspaceState> FocusWindow(string windowId)
    {
        this.RequireSameBrain();
        return string.IsNullOrWhiteSpace(windowId) ? Read() : MutateCurrentAsync("focus", state => WorkspaceWindowOps.ApplyFocusWindow(state, windowId.Trim()));
    }

    public Task<WorkspaceState> CloseWindow(string target)
    {
        this.RequireSameBrain();
        return string.IsNullOrWhiteSpace(target) ? Read() : MutateCurrentAsync("close-win", state => WorkspaceWindowOps.ApplyCloseWindow(state, target.Trim()));
    }

    public Task<WorkspaceState> SelectTab(string windowId, int tabIndex)
    {
        this.RequireSameBrain();
        return string.IsNullOrWhiteSpace(windowId) ? Read() : MutateCurrentAsync("tab", state => WorkspaceWindowOps.ApplySelectTab(state, windowId, tabIndex));
    }

    public Task<WorkspaceState> NewTab(string? windowId = null, string appId = "ino")
    {
        this.RequireSameBrain();
        var normalizedApp = NormalizeAppKey(string.IsNullOrWhiteSpace(appId) ? "ino" : appId);
        return MutateCurrentAsync("newtab", state => WorkspaceWindowOps.ApplyNewTab(Id.Brain, state, windowId, normalizedApp));
    }

    public Task<WorkspaceState> SetPinned(string appId, bool pinned)
    {
        this.RequireSameBrain();
        if (string.IsNullOrWhiteSpace(appId)) { return Read(); }
        var normalizedApp = NormalizeAppKey(appId);
        var shortId = AppRef.TryParse(Id.Brain, normalizedApp, out var appRef) ? appRef.Name : appId.Trim().ToLowerInvariant();
        return string.IsNullOrWhiteSpace(shortId) ? Read() : MutateCurrentAsync("pin", state => WorkspaceWindowOps.ApplySetPinned(state, shortId, normalizedApp, pinned));
    }

    public Task<WorkspaceState> ToggleFavourite(string windowId)
    {
        this.RequireSameBrain();
        return string.IsNullOrWhiteSpace(windowId) ? Read() : MutateCurrentAsync("fav", state => WorkspaceWindowOps.ApplyToggleFavourite(state, windowId));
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

    private WorkspaceStorage BuildAppliedStorage(WorkspaceStorage state, WorkspaceUpdate next, string operationId, string digest)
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
    }

    private async Task<bool> CommitAsync(string operationId, long expectedRevision, Func<WorkspaceStorage, WorkspaceStorage> change)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operationId);
        if (Snapshot.Operations.Contains(operationId, StringComparer.Ordinal)) { return false; }
        if (expectedRevision != Snapshot.Revision)
        {
            throw new RevisionConflictException($"Expected revision {expectedRevision}; current revision is {Snapshot.Revision}.", Snapshot.Revision);
        }
        var next = change(Snapshot).Advanced(operationId);
        await Save(next, new WorkspaceChanged(BrainId, next.Revision));
        return true;
    }

    private async Task<WorkspaceState> Change(string operationId, long expectedRevision, Func<WorkspaceStorage, WorkspaceStorage> change)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operationId);
        if (operationId.Length > 256) { throw new ArgumentException("An operation id has at most 256 characters.", nameof(operationId)); }
        await CommitAsync(operationId, expectedRevision, state => change(Seed(state)));
        return await Read();
    }

    private async Task<WorkspaceState> MutateCurrentAsync(string prefix, Func<WorkspaceStorage, WorkspaceStorage> mutator)
    {
        var current = Seed(Snapshot);
        return ReferenceEquals(mutator(current), current) ? await Read() : await Change(NewOpId(prefix), Snapshot.Revision, mutator);
    }

    private async Task<bool> ShippedCaller(params string[] names)
    {
        var contextCaller = this.Caller;
        string? matchedName = null;
        if (CallerRules.IsApp(contextCaller, out var callerAppKey) && contextCaller!.Brain == Id.Brain)
        {
            matchedName = names.FirstOrDefault(name => callerAppKey == AppRef.Of(Id.Brain, name).Key);
        }
        else if (contextCaller is { Inside: true, Via: { } via } && via.Brain == Id.Brain && contextCaller.Brain == Id.Brain && !CallerRules.IsApp(contextCaller, out _))
        {
            matchedName = names.FirstOrDefault(name => via == AppRef.Of(Id.Brain, name).ScreenNeuron);
        }
        if (matchedName is null) { return false; }

        var appKey = AppRef.Of(Id.Brain, matchedName).Key;
        return BuiltInSoftware.Is(await (proxies is not null ? proxies.Get<IApp>(PlainNeuronContracts.IdOf(typeof(IApp), appKey)) : Get<IApp>(PlainNeuronContracts.IdOf(typeof(IApp), appKey))).Read(), matchedName);
    }

    private void ValidateApplyInput(WorkspaceUpdate next, string operationId)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentException.ThrowIfNullOrWhiteSpace(operationId);
        if (operationId.Length > 256) { throw new ArgumentException("An operation id has at most 256 characters."); }
        CheckViews(next.OpenViews);
        CheckViews(next.Pins);
        if (next.FocusedViewId is { } focus && !next.OpenViews.Any(view => view.Id == focus)) { throw new ArgumentException("Focus must name an open view."); }
        if (next.Windows is { } windows) { CheckWindows(windows, next.OpenViews); }
        if (next.Favourites is { } favourites) { CheckFavourites(favourites); }
    }
}
