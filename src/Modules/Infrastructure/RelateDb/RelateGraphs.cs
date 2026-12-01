using System.Collections.Concurrent;
using DigitalBrain;
using DigitalBrain.Access;
using IntoChat.OS.Modules.LocalDisk;

namespace IntoChat.OS.Modules.RelateDb;

// One embedded store per brain, opened on first use at {home}/brains/{brain}/relate.rl, or in memory when the host names
// no home. The process-wide {home}/relate.rl of earlier builds is never opened, moved or deleted here: no brain owns it.
internal sealed class RelateGraphs(BrainWorkspaceRoots? roots) : IRelateGraphs, IDisposable
{
    private readonly ConcurrentDictionary<BrainId, Lazy<RelateGraphService>> _stores = new();

    public IRelateGraph For(BrainId brain)
        => _stores.GetOrAdd(brain, b => new Lazy<RelateGraphService>(() => new RelateGraphService(roots?.Relate(b)))).Value;

    public void Dispose()
    {
        foreach (var store in _stores.Values.Where(static s => s.IsValueCreated)) { store.Value.Dispose(); }
        _stores.Clear();
    }
}

// The graph a host request reaches (the RelateDB Studio): the store of the stamped caller's own brain, read on every call.
// The brain comes from the caller the edge stamped, never from the request or settings; no caller reaches no store.
internal sealed class CallerRelateGraph(ICallerAmbient callers, IRelateGraphs graphs) : IRelateGraph
{
    private IRelateGraph Own => graphs.For(callers.Current?.Brain
        ?? throw new UnauthorizedAccessException("RelateDB answers only a stamped caller, from that caller's own brain."));

    public bool IsAvailable => Own.IsAvailable;

    public string? UnavailableReason => Own.UnavailableReason;

    public Task<RelateQueryResult> QueryAsync(string cypher, IReadOnlyDictionary<string, object?>? parameters = null, CancellationToken ct = default)
        => Own.QueryAsync(cypher, parameters, ct);

    public Task<RelateQueryResult> QueryBoundedAsync(string cypher, IReadOnlyDictionary<string, object?>? parameters, RelateQueryBounds bounds, CancellationToken ct = default)
        => Own.QueryBoundedAsync(cypher, parameters, bounds, ct);

    public Task<RelateQueryResult> UpsertNodeAsync(string label, string keyProperty, object keyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
        => Own.UpsertNodeAsync(label, keyProperty, keyValue, properties, ct);

    public Task<RelateQueryResult> UpsertRelationshipAsync(string fromLabel, string fromKeyProperty, object fromKeyValue, string relationshipType,
        string toLabel, string toKeyProperty, object toKeyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
        => Own.UpsertRelationshipAsync(fromLabel, fromKeyProperty, fromKeyValue, relationshipType, toLabel, toKeyProperty, toKeyValue, properties, ct);

    public Task<RelateGraphSnapshot> SnapshotAsync(int maxNodes = 250, int maxRelationships = 500, CancellationToken ct = default)
        => Own.SnapshotAsync(maxNodes, maxRelationships, ct);

    // The stores belong to RelateGraphs.
    public void Dispose() { }
}
