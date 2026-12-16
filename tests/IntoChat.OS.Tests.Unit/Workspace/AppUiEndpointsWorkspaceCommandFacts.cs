using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.Flutter;
using IntoChat.OS.Modules.Flutter.Workspace;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Workspace;

public sealed class AppUiEndpointsWorkspaceCommandFacts
{
    private const string Scope = "owner";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Caller OwnerCaller()
        => IntoChat.OS.Tests.TestEdge.Authority.Person(Scope, Scope, new BrainId(Scope));

    private sealed class ScriptedWorkspace : IWorkspace
    {
        private readonly Func<int, WorkspaceState> _onClose;
        private readonly Func<int, WorkspaceState> _onOpenWindow;
        private readonly Func<int, WorkspaceState> _onCloseWindow;
        private readonly Func<int, WorkspaceState> _onRead;

        public int ReadCalls { get; private set; }
        public int CloseCalls { get; private set; }
        public int OpenWindowCalls { get; private set; }
        public int CloseWindowCalls { get; private set; }
        public List<long> CloseExpectedRevisions { get; } = [];

        public ScriptedWorkspace(
            Func<int, WorkspaceState>? onClose = null,
            Func<int, WorkspaceState>? onOpenWindow = null,
            Func<int, WorkspaceState>? onCloseWindow = null,
            Func<int, WorkspaceState>? onRead = null)
        {
            _onClose = onClose ?? (_ => new WorkspaceState(1L, [Scope], []));
            _onOpenWindow = onOpenWindow ?? (_ => new WorkspaceState(1L, [Scope], []));
            _onCloseWindow = onCloseWindow ?? (_ => new WorkspaceState(1L, [Scope], []));
            _onRead = onRead ?? (call => new WorkspaceState(call, [Scope], []));
        }

        public Task<WorkspaceState> Read()
        {
            ReadCalls++;
            return Task.FromResult(_onRead(ReadCalls));
        }

        public Task<WorkspaceState> Close(string app, string operationId, long expectedRevision)
        {
            CloseCalls++;
            CloseExpectedRevisions.Add(expectedRevision);
            return Task.FromResult(_onClose(CloseCalls));
        }

        public Task<WorkspaceState> OpenWindow(string appId)
        {
            OpenWindowCalls++;
            return Task.FromResult(_onOpenWindow(OpenWindowCalls));
        }

        public Task<WorkspaceState> CloseWindow(string target)
        {
            CloseWindowCalls++;
            return Task.FromResult(_onCloseWindow(CloseWindowCalls));
        }

        public Task<WorkspaceState> Apply(WorkspaceUpdate next, string operationId, long expectedRevision)
            => throw new NotSupportedException();

        public Task<WorkspaceState> Show(string app, string operationId, long expectedRevision)
            => throw new NotSupportedException();

        public Task<WorkspaceState> Back(string operationId, long expectedRevision)
            => throw new NotSupportedException();

        public Task<WorkspaceState> Home(string operationId, long expectedRevision)
            => throw new NotSupportedException();
    }

    private sealed class StubBrain(IWorkspace workspace) : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class
        {
            if (typeof(T) == typeof(IWorkspace)
                && id == new NeuronId(new BrainId(Scope), IWorkspace.Type, IWorkspace.DefaultKey))
            {
                return (T)workspace;
            }
            throw new InvalidOperationException($"Unexpected neuron lookup: {typeof(T).Name} {id}");
        }
    }

    private sealed class TestOSProxies(TestOS os) : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class => os.Get<T>(id);
    }

    [Fact]
    public async Task ExecuteWorkspaceCommand_retries_once_on_RevisionConflictException_and_returns_200()
    {
        var workspace = new ScriptedWorkspace(
            onRead: call => new WorkspaceState(call == 1 ? 4L : 5L, [Scope], []),
            onClose: attempt => attempt == 1
                ? throw new RevisionConflictException("stale", 5L)
                : new WorkspaceState(6L, [Scope], []));

        var result = await AppUiEndpoints.ExecuteWorkspaceCommand(
            new WorkspaceCommandRequest("desktop.close-app", AppId: "calculator"),
            new StubBrain(workspace),
            Scope,
            Ct,
            OwnerCaller());

        Assert.Equal(StatusCodes.Status200OK, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        Assert.Equal(2, workspace.ReadCalls);
        Assert.Equal(2, workspace.CloseCalls);
        Assert.Equal([4L, 5L], workspace.CloseExpectedRevisions);
    }

    [Fact]
    public async Task ExecuteWorkspaceCommand_returns_409_when_RevisionConflictException_persists_after_retry()
    {
        var workspace = new ScriptedWorkspace(
            onOpenWindow: _ => throw new RevisionConflictException("persistent conflict", 9L));

        var result = await AppUiEndpoints.ExecuteWorkspaceCommand(
            new WorkspaceCommandRequest("desktop.open", AppId: "calculator"),
            new StubBrain(workspace),
            Scope,
            Ct,
            OwnerCaller());

        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        Assert.Equal(2, workspace.OpenWindowCalls);
    }

    [Fact]
    public async Task ExecuteWorkspaceCommand_maps_ArgumentException_to_400()
    {
        var workspace = new ScriptedWorkspace(
            onOpenWindow: _ => throw new ArgumentException("Invalid app identifier."));

        var fromWorkspace = await AppUiEndpoints.ExecuteWorkspaceCommand(
            new WorkspaceCommandRequest("desktop.open", AppId: "bad"),
            new StubBrain(workspace),
            Scope,
            Ct,
            OwnerCaller());

        Assert.Equal(StatusCodes.Status400BadRequest, Assert.IsAssignableFrom<IStatusCodeHttpResult>(fromWorkspace).StatusCode);

        var emptyCloseApp = await AppUiEndpoints.ExecuteWorkspaceCommand(
            new WorkspaceCommandRequest("desktop.close-app", AppId: " "),
            new StubBrain(workspace),
            Scope,
            Ct,
            OwnerCaller());

        Assert.Equal(StatusCodes.Status400BadRequest, Assert.IsAssignableFrom<IStatusCodeHttpResult>(emptyCloseApp).StatusCode);
    }

    [Fact]
    public async Task ExecuteWorkspaceCommand_maps_KeyNotFoundException_to_404()
    {
        var workspace = new ScriptedWorkspace(
            onCloseWindow: _ => throw new KeyNotFoundException("Window not found."));

        var result = await AppUiEndpoints.ExecuteWorkspaceCommand(
            new WorkspaceCommandRequest("desktop.close", Target: "missing-win"),
            new StubBrain(workspace),
            Scope,
            Ct,
            OwnerCaller());

        Assert.Equal(StatusCodes.Status404NotFound, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task ExecuteWorkspaceCommand_maps_TimeoutException_to_503()
    {
        var workspace = new ScriptedWorkspace(
            onOpenWindow: _ => throw new TimeoutException("Grain timed out."));

        var result = await AppUiEndpoints.ExecuteWorkspaceCommand(
            new WorkspaceCommandRequest("desktop.open", AppId: "calculator"),
            new StubBrain(workspace),
            Scope,
            Ct,
            OwnerCaller());

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task WorkspaceNeuron_close_app_is_idempotent_when_app_is_already_absent()
    {
        await using var os = TestOS.Local().Register(typeof(FlutterModule).Assembly);
        var brainId = new BrainId(Scope);
        var caller = os.Edge.Person(Scope, Scope, brainId);
        using var _ = os.Edge.Enter(caller);

        var proxies = new TestOSProxies(os);
        var ws = os.Get<IWorkspace>(new NeuronId(brainId, IWorkspace.Type, IWorkspace.DefaultKey));

        var openResult = await AppUiEndpoints.ExecuteWorkspaceCommand(
            new WorkspaceCommandRequest("desktop.open", AppId: "calculator"),
            proxies,
            Scope,
            Ct,
            caller);
        Assert.Equal(StatusCodes.Status200OK, Assert.IsAssignableFrom<IStatusCodeHttpResult>(openResult).StatusCode);

        var opened = await ws.Read();
        var staleRevision = opened.Revision;
        Assert.Contains($"{Scope}/apps/calculator", opened.Open);

        var firstClose = await AppUiEndpoints.ExecuteWorkspaceCommand(
            new WorkspaceCommandRequest("desktop.close-app", AppId: "calculator"),
            proxies,
            Scope,
            Ct,
            caller);
        Assert.Equal(StatusCodes.Status200OK, Assert.IsAssignableFrom<IStatusCodeHttpResult>(firstClose).StatusCode);

        var afterFirstClose = await ws.Read();
        Assert.DoesNotContain($"{Scope}/apps/calculator", afterFirstClose.Open);
        Assert.DoesNotContain(afterFirstClose.OpenViews ?? [], v => v.App == $"{Scope}/apps/calculator");

        // Second close-app via endpoint and direct stale-revision Close on WorkspaceNeuron must stay 200 / no-op.
        var secondClose = await AppUiEndpoints.ExecuteWorkspaceCommand(
            new WorkspaceCommandRequest("desktop.close-app", AppId: "calculator"),
            proxies,
            Scope,
            Ct,
            caller);
        Assert.Equal(StatusCodes.Status200OK, Assert.IsAssignableFrom<IStatusCodeHttpResult>(secondClose).StatusCode);

        var staleRetryState = await ws.Close($"{Scope}/apps/calculator", "stale-close-retry", staleRevision);
        Assert.Equal(afterFirstClose.Revision, staleRetryState.Revision);
        Assert.DoesNotContain($"{Scope}/apps/calculator", staleRetryState.Open);
    }

    [Fact]
    public async Task ExecuteWorkspaceCommand_close_app_unknown_app_returns_200_idempotently_without_bumping_revision()
    {
        await using var os = TestOS.Local().Register(typeof(FlutterModule).Assembly);
        var brainId = new BrainId(Scope);
        var caller = os.Edge.Person(Scope, Scope, brainId);
        using var _ = os.Edge.Enter(caller);

        var proxies = new TestOSProxies(os);
        var ws = os.Get<IWorkspace>(new NeuronId(brainId, IWorkspace.Type, IWorkspace.DefaultKey));
        var before = await ws.Read();

        var result = await AppUiEndpoints.ExecuteWorkspaceCommand(
            new WorkspaceCommandRequest("desktop.close-app", AppId: "nonexistent-unknown-app"),
            proxies,
            Scope,
            Ct,
            caller);

        Assert.Equal(StatusCodes.Status200OK, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        var after = await ws.Read();
        Assert.Equal(before.Revision, after.Revision);
    }

    [Fact]
    public async Task ExecuteWorkspaceCommand_close_app_and_open_race_recovers_on_single_conflict_and_returns_409_on_two_conflicts()
    {
        await using var os = TestOS.Local().Register(typeof(FlutterModule).Assembly);
        var brainId = new BrainId(Scope);
        var caller = os.Edge.Person(Scope, Scope, brainId);
        using var _ = os.Edge.Enter(caller);

        var realWs = os.Get<IWorkspace>(new NeuronId(brainId, IWorkspace.Type, IWorkspace.DefaultKey));
        await realWs.OpenWindow("calculator");

        // 1. Boundary: 1 concurrent OpenWindow between Read() and Close() causes 1 RevisionConflictException -> retry recovers 200.
        var singleConflictWs = new RacingWorkspace(realWs, conflictsToInject: 1, raceAppId: "settings");
        var singleResult = await AppUiEndpoints.ExecuteWorkspaceCommand(
            new WorkspaceCommandRequest("desktop.close-app", AppId: "calculator"),
            new StubBrain(singleConflictWs),
            Scope,
            Ct,
            caller);

        Assert.Equal(StatusCodes.Status200OK, Assert.IsAssignableFrom<IStatusCodeHttpResult>(singleResult).StatusCode);
        Assert.Equal(2, singleConflictWs.CloseAttempts);

        var stateAfterSingle = await realWs.Read();
        Assert.DoesNotContain($"{Scope}/apps/calculator", stateAfterSingle.Open);
        Assert.Contains($"{Scope}/apps/settings", stateAfterSingle.Open);

        // 2. Boundary: 2 consecutive concurrent OpenWindow conflicts exhaust the retry budget -> 409 Conflict.
        await realWs.OpenWindow("calculator");
        var doubleConflictWs = new RacingWorkspace(realWs, conflictsToInject: 2, raceAppId: "marketplace");
        var doubleResult = await AppUiEndpoints.ExecuteWorkspaceCommand(
            new WorkspaceCommandRequest("desktop.close-app", AppId: "calculator"),
            new StubBrain(doubleConflictWs),
            Scope,
            Ct,
            caller);

        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsAssignableFrom<IStatusCodeHttpResult>(doubleResult).StatusCode);
        Assert.Equal(2, doubleConflictWs.CloseAttempts);
        var stateAfterDouble = await realWs.Read();
        Assert.Contains($"{Scope}/apps/calculator", stateAfterDouble.Open);
        Assert.Contains($"{Scope}/apps/marketplace", stateAfterDouble.Open);
    }

    private sealed class RacingWorkspace(IWorkspace inner, int conflictsToInject, string raceAppId) : IWorkspace
    {
        private int _remainingConflicts = conflictsToInject;
        public int CloseAttempts { get; private set; }

        public Task<WorkspaceState> Apply(WorkspaceUpdate next, string operationId, long expectedRevision)
            => inner.Apply(next, operationId, expectedRevision);

        public Task<WorkspaceState> Show(string app, string operationId, long expectedRevision)
            => inner.Show(app, operationId, expectedRevision);

        public Task<WorkspaceState> Back(string operationId, long expectedRevision)
            => inner.Back(operationId, expectedRevision);

        public Task<WorkspaceState> Home(string operationId, long expectedRevision)
            => inner.Home(operationId, expectedRevision);

        public async Task<WorkspaceState> Close(string app, string operationId, long expectedRevision)
        {
            CloseAttempts++;
            if (_remainingConflicts > 0)
            {
                _remainingConflicts--;
                // Simulate concurrent open winning the grain turn after Read() captured expectedRevision.
                await inner.OpenWindow(raceAppId);
            }

            return await inner.Close(app, operationId, expectedRevision);
        }

        public Task<WorkspaceState> OpenWindow(string appId) => inner.OpenWindow(appId);
        public Task<WorkspaceState> FocusWindow(string windowId) => inner.FocusWindow(windowId);
        public Task<WorkspaceState> CloseWindow(string target) => inner.CloseWindow(target);
        public Task<WorkspaceState> SelectTab(string windowId, int tabIndex) => inner.SelectTab(windowId, tabIndex);
        public Task<WorkspaceState> NewTab(string? windowId = null, string appId = "ino") => inner.NewTab(windowId, appId);
        public Task<WorkspaceState> SetPinned(string appId, bool pinned) => inner.SetPinned(appId, pinned);
        public Task<WorkspaceState> ToggleFavourite(string windowId) => inner.ToggleFavourite(windowId);
        public Task<WorkspaceState> Read() => inner.Read();
    }
}
