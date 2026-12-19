using System.ComponentModel;
using DigitalBrain.Access;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

[NeuronAlias("microsoft.roslyn"), DefaultNeuronType("microsoft.roslyn")]
public interface IRoslyn
{
    Task<WorkspaceReceipt> Open(OpenWorkspace request);

    Task<WorkspaceReceipt> Reload();

    [DigitalBrain.Contracts.ReadOnlyCall]
    Task<WorkspaceSnapshot> Read();

    [DigitalBrain.Contracts.ReadOnlyCall]
    Task<SymbolSearchResult> FindSymbols(SymbolSearch query, CancellationToken cancellationToken = default);

    [DigitalBrain.Contracts.ReadOnlyCall]
    Task<ReferenceSearchResult> References(ReferenceSearch query, CancellationToken cancellationToken = default);

    [DigitalBrain.Contracts.ReadOnlyCall]
    Task<DiagnosticsResult> Diagnostics(DiagnosticsQuery query, CancellationToken cancellationToken = default);

    [DigitalBrain.Contracts.ReadOnlyCall]
    Task<SolutionMap> Map(MapQuery query, CancellationToken cancellationToken = default);

    [DigitalBrain.Contracts.ReadOnlyCall]
    Task<Skeleton> Skeleton(SkeletonQuery query, CancellationToken cancellationToken = default);

    [DigitalBrain.Contracts.ReadOnlyCall]
    Task<MemberSource> Member(MemberQuery query, CancellationToken cancellationToken = default);

    [DigitalBrain.Contracts.ReadOnlyCall]
    Task<CallersResult> Callers(CallersQuery query, CancellationToken cancellationToken = default);

    [DigitalBrain.Contracts.ReadOnlyCall]
    Task<SymbolSearchResult> Implementations(ImplementationsQuery query, CancellationToken cancellationToken = default);

    [DigitalBrain.Contracts.ReadOnlyCall]
    Task<SymbolSearchResult> Derived(DerivedQuery query, CancellationToken cancellationToken = default);

    Task<EditCheck> CheckEdits(IReadOnlyList<EditRequest> edits, CancellationToken cancellationToken = default);

    Task<EditCommit> CommitEdits(IReadOnlyList<EditRequest> edits, CancellationToken cancellationToken = default);
}

[NeuronAlias("roslyn.codegraph"), DefaultNeuronType("roslyn.codegraph"), DefaultNeuronKey(DefaultKey)]
[Public]
[Description("Fast read-only Roslyn C# symbol search, file outline, and call-graph index over allowlisted repositories.")]
public interface ICodeGraph
{
    const string DefaultKey = "roslyn/codegraph";

    static string Key(string brainId) => $"{brainId}/roslyn/codegraph";

    Task<CodeIndexStatus> IndexRepository(string repositoryPathOrId, bool force = false, CancellationToken cancellationToken = default);

    [DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves]
    Task<CodeSymbolSearchResult> SearchSymbols(string repositoryPathOrId, string query, int limit = 20, CancellationToken cancellationToken = default);

    [DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves]
    Task<CodeFileOutline> FileOutline(string repositoryPathOrId, string relativeFilePath, CancellationToken cancellationToken = default);

    [DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves]
    Task<CodeCallersResult> FindCallers(string repositoryPathOrId, string symbolName, int limit = 20, CancellationToken cancellationToken = default);
}
