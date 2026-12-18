using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Sandbox.Wire;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

// One workspace per deployment (06-06a): a cluster-scoped singleton in the system brain, keyed by the configured workspace key
// (R4-19), "system/microsoft.roslyn/{WorkspaceKey}".
[Neuron("microsoft.roslyn")]
internal sealed class RoslynNeuron(
    IServiceProvider? services = null,
    IRoslynSandboxBridge? bridge = null,
    TimeProvider? clock = null)
    : DigitalBrain.Neurons.Neuron<RoslynState>, IRoslyn
{
    internal const string Type = "microsoft.roslyn";

    // The brain cluster-scoped singletons live in (R4-19).
    internal const string SystemBrain = "system";

    private WorkspaceState? Current => State.Workspace;

    private string FullKey => $"{Id.Brain.Value}/{Id.Key}";

    private TimeProvider Clock => clock ?? Context.Time;

    private IRoslynSandboxBridge ResolveBridge()
        => bridge
            ?? services?.GetService(typeof(IRoslynSandboxBridge)) as IRoslynSandboxBridge
#if DEBUG
            ?? IRoslynSandboxBridge.TestDefault
#endif
            ?? UnconfiguredRoslynSandboxBridge.Instance;

    public async Task<WorkspaceReceipt> Open(OpenWorkspace request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.SolutionPath))
        {
            throw new ArgumentException("solution path is blank", nameof(request));
        }

        var generation = Current?.Generation ?? 0;
        if (request.ExpectedVersion is { } expected && expected != generation)
        {
            throw new InvalidOperationException(
                $"expected generation {expected} but the workspace is at {generation}. Read the workspace and retry with the generation it reports.");
        }

        var status = await ResolveBridge().CallRoslynAsync(
            RoslynBridgeOperations.WorkspaceOpen,
            new RoslynWorkspaceOpenWireRequest(request.SolutionPath),
            RoslynWireJsonContext.Default.RoslynWorkspaceOpenWireRequest,
            RoslynWireJsonContext.Default.RoslynWorkspaceStatusWireResponse,
            CancellationToken.None).ConfigureAwait(true);

        var map = await CacheMapAsync(status).ConfigureAwait(true);
        generation++;
        await Save(
            new RoslynState { Workspace = new WorkspaceState(request.SolutionPath, generation, Clock.GetUtcNow(), map, status.Detail) },
            new CodingWorkspaceChanged(FullKey, generation, status.Phase)).ConfigureAwait(true);
        return new WorkspaceReceipt(FullKey, generation);
    }

    public async Task<WorkspaceReceipt> Reload()
    {
        var live = await ReadLiveStatusAsync(CancellationToken.None).ConfigureAwait(true);
        var path = Current?.SolutionPath ?? live.SolutionPath;
        if (path is null)
        {
            throw new InvalidOperationException("No solution has been opened. Open a solution before reloading.");
        }

        var status = live.Phase == WorkspacePhase.NotOpened
            ? await ResolveBridge().CallRoslynAsync(
                RoslynBridgeOperations.WorkspaceOpen,
                new RoslynWorkspaceOpenWireRequest(path),
                RoslynWireJsonContext.Default.RoslynWorkspaceOpenWireRequest,
                RoslynWireJsonContext.Default.RoslynWorkspaceStatusWireResponse,
                CancellationToken.None).ConfigureAwait(true)
            : await ResolveBridge().CallRoslynAsync(
                RoslynBridgeOperations.WorkspaceReload,
                new RoslynEmptyWireRequest(),
                RoslynWireJsonContext.Default.RoslynEmptyWireRequest,
                RoslynWireJsonContext.Default.RoslynWorkspaceStatusWireResponse,
                CancellationToken.None).ConfigureAwait(true);

        var map = await CacheMapAsync(status).ConfigureAwait(true);
        var generation = (Current?.Generation ?? 0) + 1;
        await Save(
            new RoslynState { Workspace = new WorkspaceState(path, generation, Clock.GetUtcNow(), map, status.Detail) },
            new CodingWorkspaceChanged(FullKey, generation, status.Phase)).ConfigureAwait(true);
        return new WorkspaceReceipt(FullKey, generation);
    }

    [DigitalBrain.Contracts.ReadOnlyCall]
    public async Task<WorkspaceSnapshot> Read()
    {
        var live = await ReadLiveStatusAsync(CancellationToken.None).ConfigureAwait(true);
        return new WorkspaceSnapshot(
            Current?.SolutionPath ?? live.SolutionPath,
            live.Phase,
            live.ProjectCount,
            live.DocumentCount,
            live.Detail ?? Current?.Detail,
            Current?.Generation ?? 0,
            live.ReloadNeeded);
    }

    [DigitalBrain.Contracts.ReadOnlyCall]
    public Task<SymbolSearchResult> FindSymbols(SymbolSearch query, CancellationToken cancellationToken = default)
        => ResolveBridge().CallRoslynAsync(
            RoslynBridgeOperations.WorkspaceFindSymbols,
            query,
            RoslynWireJsonContext.Default.SymbolSearch,
            RoslynWireJsonContext.Default.SymbolSearchResult,
            cancellationToken);

    [DigitalBrain.Contracts.ReadOnlyCall]
    public Task<ReferenceSearchResult> References(ReferenceSearch query, CancellationToken cancellationToken = default)
        => ResolveBridge().CallRoslynAsync(
            RoslynBridgeOperations.WorkspaceReferences,
            query,
            RoslynWireJsonContext.Default.ReferenceSearch,
            RoslynWireJsonContext.Default.ReferenceSearchResult,
            cancellationToken);

    [DigitalBrain.Contracts.ReadOnlyCall]
    public Task<DiagnosticsResult> Diagnostics(DiagnosticsQuery query, CancellationToken cancellationToken = default)
        => ResolveBridge().CallRoslynAsync(
            RoslynBridgeOperations.WorkspaceDiagnostics,
            query,
            RoslynWireJsonContext.Default.DiagnosticsQuery,
            RoslynWireJsonContext.Default.DiagnosticsResult,
            cancellationToken);

    [DigitalBrain.Contracts.ReadOnlyCall]
    public async Task<SolutionMap> Map(MapQuery query, CancellationToken cancellationToken = default)
    {
        var live = await ReadLiveStatusAsync(cancellationToken).ConfigureAwait(true);
        if (live.Phase == WorkspacePhase.Ready)
        {
            return await ResolveBridge().CallRoslynAsync(
                RoslynBridgeOperations.WorkspaceMap,
                query,
                RoslynWireJsonContext.Default.MapQuery,
                RoslynWireJsonContext.Default.SolutionMap,
                cancellationToken).ConfigureAwait(true);
        }

        return Current?.LastMap ?? throw new WorkspaceNotReadyException(
            new WorkspaceStatus(live.Phase, live.SolutionPath, live.ProjectCount, live.DocumentCount, live.Detail, live.ReloadNeeded));
    }

    [DigitalBrain.Contracts.ReadOnlyCall]
    public Task<Skeleton> Skeleton(SkeletonQuery query, CancellationToken cancellationToken = default)
        => ResolveBridge().CallRoslynAsync(
            RoslynBridgeOperations.WorkspaceSkeleton,
            query,
            RoslynWireJsonContext.Default.SkeletonQuery,
            RoslynWireJsonContext.Default.Skeleton,
            cancellationToken);

    [DigitalBrain.Contracts.ReadOnlyCall]
    public Task<MemberSource> Member(MemberQuery query, CancellationToken cancellationToken = default)
        => ResolveBridge().CallRoslynAsync(
            RoslynBridgeOperations.WorkspaceMember,
            query,
            RoslynWireJsonContext.Default.MemberQuery,
            RoslynWireJsonContext.Default.MemberSource,
            cancellationToken);

    [DigitalBrain.Contracts.ReadOnlyCall]
    public Task<CallersResult> Callers(CallersQuery query, CancellationToken cancellationToken = default)
        => ResolveBridge().CallRoslynAsync(
            RoslynBridgeOperations.WorkspaceCallers,
            query,
            RoslynWireJsonContext.Default.CallersQuery,
            RoslynWireJsonContext.Default.CallersResult,
            cancellationToken);

    [DigitalBrain.Contracts.ReadOnlyCall]
    public Task<SymbolSearchResult> Implementations(ImplementationsQuery query, CancellationToken cancellationToken = default)
        => ResolveBridge().CallRoslynAsync(
            RoslynBridgeOperations.WorkspaceImplementations,
            query,
            RoslynWireJsonContext.Default.ImplementationsQuery,
            RoslynWireJsonContext.Default.SymbolSearchResult,
            cancellationToken);

    [DigitalBrain.Contracts.ReadOnlyCall]
    public Task<SymbolSearchResult> Derived(DerivedQuery query, CancellationToken cancellationToken = default)
        => ResolveBridge().CallRoslynAsync(
            RoslynBridgeOperations.WorkspaceDerived,
            query,
            RoslynWireJsonContext.Default.DerivedQuery,
            RoslynWireJsonContext.Default.SymbolSearchResult,
            cancellationToken);

    public Task<EditCheck> CheckEdits(IReadOnlyList<EditRequest> edits, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(edits);
        return ResolveBridge().CallRoslynAsync(
            RoslynBridgeOperations.WorkspaceCheckEdits,
            new RoslynEditSetWireRequest(edits.ToArray()),
            RoslynWireJsonContext.Default.RoslynEditSetWireRequest,
            RoslynWireJsonContext.Default.EditCheck,
            cancellationToken);
    }

    public Task<EditCommit> CommitEdits(IReadOnlyList<EditRequest> edits, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(edits);
        return ResolveBridge().CallRoslynAsync(
            RoslynBridgeOperations.WorkspaceCommitEdits,
            new RoslynEditSetWireRequest(edits.ToArray()),
            RoslynWireJsonContext.Default.RoslynEditSetWireRequest,
            RoslynWireJsonContext.Default.EditCommit,
            cancellationToken);
    }

    // A silo that restarted still knows which solution this workspace had open.
    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Current is { } current)
        {
            var live = await ReadLiveStatusAsync(cancellationToken).ConfigureAwait(true);
            if (live.Phase == WorkspacePhase.NotOpened)
            {
                _ = ResolveBridge().CallRoslynAsync(
                    RoslynBridgeOperations.WorkspaceOpen,
                    new RoslynWorkspaceOpenWireRequest(current.SolutionPath),
                    RoslynWireJsonContext.Default.RoslynWorkspaceOpenWireRequest,
                    RoslynWireJsonContext.Default.RoslynWorkspaceStatusWireResponse,
                    CancellationToken.None);
            }
        }
    }

    private Task<RoslynWorkspaceStatusWireResponse> ReadLiveStatusAsync(CancellationToken ct)
        => ResolveBridge().CallRoslynAsync(
            RoslynBridgeOperations.WorkspaceStatus,
            new RoslynEmptyWireRequest(),
            RoslynWireJsonContext.Default.RoslynEmptyWireRequest,
            RoslynWireJsonContext.Default.RoslynWorkspaceStatusWireResponse,
            ct);

    private async Task<SolutionMap?> CacheMapAsync(RoslynWorkspaceStatusWireResponse status)
        => status.Phase == WorkspacePhase.Ready
            ? await ResolveBridge().CallRoslynAsync(
                RoslynBridgeOperations.WorkspaceMap,
                new MapQuery(),
                RoslynWireJsonContext.Default.MapQuery,
                RoslynWireJsonContext.Default.SolutionMap,
                CancellationToken.None).ConfigureAwait(true)
            : Current?.LastMap;
}

// The workspace neuron's state: the open request, durable across restarts (06-06a; WorkspaceState was the grain's state).
[GenerateSerializer, Alias("coding.roslyn-state")]
[DigitalBrain.State.ExportableState]
internal sealed class RoslynState
{
    [Id(0)] public WorkspaceState? Workspace { get; init; }
}
