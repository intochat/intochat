using System.Text.Json.Serialization.Metadata;
using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Sandbox.Wire;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

[Neuron("microsoft.roslyn")]
internal sealed class RoslynNeuron(
    IServiceProvider? services = null,
    IRoslynSandboxBridge? bridge = null,
    TimeProvider? clock = null)
    : DigitalBrain.Neurons.Neuron<RoslynState>, IRoslyn
{
    internal const string Type = "microsoft.roslyn";
    internal const string SystemBrain = "system";

    private WorkspaceState? Current => State.Workspace;
    private string FullKey => $"{Id.Brain.Value}/{Id.Key}";
    private TimeProvider Clock => clock ?? Context.Time;

    private IRoslynSandboxBridge ResolveBridge()
        => bridge
            ?? services?.GetService(typeof(IRoslynSandboxBridge)) as IRoslynSandboxBridge
            ?? UnconfiguredRoslynSandboxBridge.Instance;

    private Task<TRes> CallBridge<TReq, TRes>(
        string operation,
        TReq request,
        JsonTypeInfo<TReq> requestTypeInfo,
        JsonTypeInfo<TRes> responseTypeInfo,
        CancellationToken ct = default)
        => ResolveBridge().CallRoslynAsync(operation, request, requestTypeInfo, responseTypeInfo, ct);

    public async Task<WorkspaceReceipt> Open(OpenWorkspace request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.SolutionPath)) { throw new ArgumentException("solution path is blank", nameof(request)); }
        var generation = Current?.Generation ?? 0;
        if (request.ExpectedVersion is { } expected && expected != generation)
        {
            throw new InvalidOperationException(
                $"expected generation {expected} but the workspace is at {generation}. Read the workspace and retry with the generation it reports.");
        }

        var status = await CallBridge(
            RoslynBridgeOperations.WorkspaceOpen,
            new RoslynWorkspaceOpenWireRequest(request.SolutionPath),
            RoslynWireJsonContext.Default.RoslynWorkspaceOpenWireRequest,
            RoslynWireJsonContext.Default.RoslynWorkspaceStatusWireResponse).ConfigureAwait(true);

        return await CommitWorkspaceStateAsync(request.SolutionPath, generation + 1, status).ConfigureAwait(true);
    }

    public async Task<WorkspaceReceipt> Reload()
    {
        var live = await ReadLiveStatusAsync(CancellationToken.None).ConfigureAwait(true);
        var path = Current?.SolutionPath ?? live.SolutionPath
            ?? throw new InvalidOperationException("No solution has been opened. Open a solution before reloading.");

        var status = live.Phase == WorkspacePhase.NotOpened
            ? await CallBridge(
                RoslynBridgeOperations.WorkspaceOpen,
                new RoslynWorkspaceOpenWireRequest(path),
                RoslynWireJsonContext.Default.RoslynWorkspaceOpenWireRequest,
                RoslynWireJsonContext.Default.RoslynWorkspaceStatusWireResponse).ConfigureAwait(true)
            : await CallBridge(
                RoslynBridgeOperations.WorkspaceReload,
                new RoslynEmptyWireRequest(),
                RoslynWireJsonContext.Default.RoslynEmptyWireRequest,
                RoslynWireJsonContext.Default.RoslynWorkspaceStatusWireResponse).ConfigureAwait(true);

        return await CommitWorkspaceStateAsync(path, (Current?.Generation ?? 0) + 1, status).ConfigureAwait(true);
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
        => CallBridge(RoslynBridgeOperations.WorkspaceFindSymbols, query, RoslynWireJsonContext.Default.SymbolSearch, RoslynWireJsonContext.Default.SymbolSearchResult, cancellationToken);

    [DigitalBrain.Contracts.ReadOnlyCall]
    public Task<ReferenceSearchResult> References(ReferenceSearch query, CancellationToken cancellationToken = default)
        => CallBridge(RoslynBridgeOperations.WorkspaceReferences, query, RoslynWireJsonContext.Default.ReferenceSearch, RoslynWireJsonContext.Default.ReferenceSearchResult, cancellationToken);

    [DigitalBrain.Contracts.ReadOnlyCall]
    public Task<DiagnosticsResult> Diagnostics(DiagnosticsQuery query, CancellationToken cancellationToken = default)
        => CallBridge(RoslynBridgeOperations.WorkspaceDiagnostics, query, RoslynWireJsonContext.Default.DiagnosticsQuery, RoslynWireJsonContext.Default.DiagnosticsResult, cancellationToken);

    [DigitalBrain.Contracts.ReadOnlyCall]
    public async Task<SolutionMap> Map(MapQuery query, CancellationToken cancellationToken = default)
    {
        var live = await ReadLiveStatusAsync(cancellationToken).ConfigureAwait(true);
        if (live.Phase == WorkspacePhase.Ready)
        {
            return await CallBridge(RoslynBridgeOperations.WorkspaceMap, query, RoslynWireJsonContext.Default.MapQuery, RoslynWireJsonContext.Default.SolutionMap, cancellationToken).ConfigureAwait(true);
        }

        return Current?.LastMap ?? throw new WorkspaceNotReadyException(
            new WorkspaceStatus(live.Phase, live.SolutionPath, live.ProjectCount, live.DocumentCount, live.Detail, live.ReloadNeeded));
    }

    [DigitalBrain.Contracts.ReadOnlyCall]
    public Task<Skeleton> Skeleton(SkeletonQuery query, CancellationToken cancellationToken = default)
        => CallBridge(RoslynBridgeOperations.WorkspaceSkeleton, query, RoslynWireJsonContext.Default.SkeletonQuery, RoslynWireJsonContext.Default.Skeleton, cancellationToken);

    [DigitalBrain.Contracts.ReadOnlyCall]
    public Task<MemberSource> Member(MemberQuery query, CancellationToken cancellationToken = default)
        => CallBridge(RoslynBridgeOperations.WorkspaceMember, query, RoslynWireJsonContext.Default.MemberQuery, RoslynWireJsonContext.Default.MemberSource, cancellationToken);

    [DigitalBrain.Contracts.ReadOnlyCall]
    public Task<CallersResult> Callers(CallersQuery query, CancellationToken cancellationToken = default)
        => CallBridge(RoslynBridgeOperations.WorkspaceCallers, query, RoslynWireJsonContext.Default.CallersQuery, RoslynWireJsonContext.Default.CallersResult, cancellationToken);

    [DigitalBrain.Contracts.ReadOnlyCall]
    public Task<SymbolSearchResult> Implementations(ImplementationsQuery query, CancellationToken cancellationToken = default)
        => CallBridge(RoslynBridgeOperations.WorkspaceImplementations, query, RoslynWireJsonContext.Default.ImplementationsQuery, RoslynWireJsonContext.Default.SymbolSearchResult, cancellationToken);

    [DigitalBrain.Contracts.ReadOnlyCall]
    public Task<SymbolSearchResult> Derived(DerivedQuery query, CancellationToken cancellationToken = default)
        => CallBridge(RoslynBridgeOperations.WorkspaceDerived, query, RoslynWireJsonContext.Default.DerivedQuery, RoslynWireJsonContext.Default.SymbolSearchResult, cancellationToken);

    public Task<EditCheck> CheckEdits(IReadOnlyList<EditRequest> edits, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(edits);
        return CallBridge(RoslynBridgeOperations.WorkspaceCheckEdits, new RoslynEditSetWireRequest([.. edits]), RoslynWireJsonContext.Default.RoslynEditSetWireRequest, RoslynWireJsonContext.Default.EditCheck, cancellationToken);
    }

    public Task<EditCommit> CommitEdits(IReadOnlyList<EditRequest> edits, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(edits);
        return CallBridge(RoslynBridgeOperations.WorkspaceCommitEdits, new RoslynEditSetWireRequest([.. edits]), RoslynWireJsonContext.Default.RoslynEditSetWireRequest, RoslynWireJsonContext.Default.EditCommit, cancellationToken);
    }

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Current is { } current)
        {
            var live = await ReadLiveStatusAsync(cancellationToken).ConfigureAwait(true);
            if (live.Phase == WorkspacePhase.NotOpened)
            {
                _ = CallBridge(
                    RoslynBridgeOperations.WorkspaceOpen,
                    new RoslynWorkspaceOpenWireRequest(current.SolutionPath),
                    RoslynWireJsonContext.Default.RoslynWorkspaceOpenWireRequest,
                    RoslynWireJsonContext.Default.RoslynWorkspaceStatusWireResponse,
                    CancellationToken.None);
            }
        }
    }

    private async Task<WorkspaceReceipt> CommitWorkspaceStateAsync(string path, long generation, RoslynWorkspaceStatusWireResponse status)
    {
        var map = await CacheMapAsync(status).ConfigureAwait(true);
        await Save(
            new RoslynState { Workspace = new WorkspaceState(path, generation, Clock.GetUtcNow(), map, status.Detail) },
            new CodingWorkspaceChanged(FullKey, generation, status.Phase)).ConfigureAwait(true);
        return new WorkspaceReceipt(FullKey, generation);
    }

    private Task<RoslynWorkspaceStatusWireResponse> ReadLiveStatusAsync(CancellationToken ct)
        => CallBridge(RoslynBridgeOperations.WorkspaceStatus, new RoslynEmptyWireRequest(), RoslynWireJsonContext.Default.RoslynEmptyWireRequest, RoslynWireJsonContext.Default.RoslynWorkspaceStatusWireResponse, ct);

    private async Task<SolutionMap?> CacheMapAsync(RoslynWorkspaceStatusWireResponse status)
        => status.Phase == WorkspacePhase.Ready
            ? await CallBridge(RoslynBridgeOperations.WorkspaceMap, new MapQuery(), RoslynWireJsonContext.Default.MapQuery, RoslynWireJsonContext.Default.SolutionMap).ConfigureAwait(true)
            : Current?.LastMap;
}

[GenerateSerializer, Alias("coding.roslyn-state")]
[DigitalBrain.State.ExportableState]
internal sealed class RoslynState
{
    [Id(0)] public WorkspaceState? Workspace { get; init; }
}
