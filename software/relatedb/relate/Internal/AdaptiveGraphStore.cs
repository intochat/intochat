using IntoChat.Sdk.Data;
using Microsoft.Extensions.Options;
using RelateDb.Software.Relate.Contracts;

namespace RelateDb.Software.Relate.Internal;

/// <summary>
/// Selects <see cref="RelateNativeStore"/> (<c>.rl</c>) by default on supported RIDs and
/// seamlessly falls back to <see cref="PostgresGraphFallbackStore"/> (<c>WITH RECURSIVE</c> CTE)
/// when configured or when native <c>relate_ffi</c> is unavailable.
/// </summary>
internal sealed class AdaptiveGraphStore(
    IOptions<RelateOptions> options,
    RelateNativeStore nativeStore,
    PostgresGraphFallbackStore fallbackStore) : IGraphStore
{
    private volatile bool _useFallback = string.Equals(
        options.Value.Backend,
        RelateOptions.BackendPostgresCte,
        StringComparison.OrdinalIgnoreCase);

    public string BackendName => _useFallback ? fallbackStore.BackendName : nativeStore.BackendName;

    public Task<GraphQueryResult> QueryReadAsync(
        BrainId brain,
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters,
        int maxRows,
        CancellationToken ct = default)
        => ExecuteAsync(
            s => s.QueryReadAsync(brain, cypher, parameters, maxRows, ct));

    public Task<GraphQueryResult> MutateAsync(
        BrainId brain,
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters,
        CancellationToken ct = default)
        => ExecuteAsync(
            s => s.MutateAsync(brain, cypher, parameters, ct));

    public Task<GraphQueryResult> UpsertNodeAsync(
        BrainId brain,
        string label,
        string keyProperty,
        object keyValue,
        IReadOnlyDictionary<string, object?>? properties,
        CancellationToken ct = default)
        => ExecuteAsync(
            s => s.UpsertNodeAsync(brain, label, keyProperty, keyValue, properties, ct));

    public Task<GraphQueryResult> UpsertRelationshipAsync(
        BrainId brain,
        string fromLabel,
        string fromKeyProperty,
        object fromKeyValue,
        string relationshipType,
        string toLabel,
        string toKeyProperty,
        object toKeyValue,
        IReadOnlyDictionary<string, object?>? properties,
        CancellationToken ct = default)
        => ExecuteAsync(
            s => s.UpsertRelationshipAsync(fromLabel, fromKeyProperty, fromKeyValue, relationshipType, toLabel, toKeyProperty, toKeyValue, properties, brain, ct));

    public Task<GraphSnapshot> SnapshotAsync(
        BrainId brain,
        int maxNodes,
        int maxRelationships,
        CancellationToken ct = default)
        => ExecuteAsync(s => s.SnapshotAsync(brain, maxNodes, maxRelationships, ct));

    public Task<string[]> ExpandNeighborIdsAsync(
        BrainId brain,
        string memoryId,
        int kHops,
        CancellationToken ct = default)
        => ExecuteAsync(s => s.ExpandNeighborIdsAsync(brain, memoryId, kHops, ct));

    public Task FlushCheckpointAsync(BrainId brain, CancellationToken ct = default)
        => ExecuteAsync(s => s.FlushCheckpointAsync(brain, ct));

    public async ValueTask DisposeAsync()
    {
        await nativeStore.DisposeAsync();
        await fallbackStore.DisposeAsync();
    }

    private async Task<T> ExecuteAsync<T>(Func<IGraphStore, Task<T>> action)
    {
        if (_useFallback)
        {
            return await action(fallbackStore);
        }

        try
        {
            return await action(nativeStore);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _useFallback = true;
            return await action(fallbackStore);
        }
    }

    private async Task ExecuteAsync(Func<IGraphStore, Task> action)
    {
        if (_useFallback)
        {
            await action(fallbackStore);
            return;
        }

        try
        {
            await action(nativeStore);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _useFallback = true;
            await action(fallbackStore);
        }
    }
}

internal static class GraphStoreInvocationExtensions
{
    internal static Task<GraphQueryResult> UpsertRelationshipAsync(
        this IGraphStore store,
        string fromLabel,
        string fromKeyProperty,
        object fromKeyValue,
        string relationshipType,
        string toLabel,
        string toKeyProperty,
        object toKeyValue,
        IReadOnlyDictionary<string, object?>? properties,
        BrainId brain,
        CancellationToken ct)
        => store.UpsertRelationshipAsync(
            brain,
            fromLabel,
            fromKeyProperty,
            fromKeyValue,
            relationshipType,
            toLabel,
            toKeyProperty,
            toKeyValue,
            properties,
            ct);
}
