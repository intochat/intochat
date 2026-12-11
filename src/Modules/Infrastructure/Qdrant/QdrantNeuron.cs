using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.Infrastructure.Qdrant;

/// <summary>
/// Brain-scoped Qdrant neuron (<c>qdrant</c>) enforcing same-brain caller isolation and
/// pinning search filters to the owning brain's partition.
/// </summary>
[Neuron(IQdrant.TypeName)]
internal sealed class QdrantNeuron(QdrantStore store) : Neuron, IQdrant
{
    public Task EnsureCollectionAsync(string collection, int vectorSize, CancellationToken ct = default)
    {
        RequireSameBrain();
        return store.EnsureCollectionAsync(collection, vectorSize, ct);
    }

    public Task UpsertAsync(string collection, QdrantPoint[] points, CancellationToken ct = default)
    {
        RequireSameBrain();
        var brainId = Id.Brain.Value;
        var stamped = points is { Length: > 0 }
            ? points.Select(p =>
            {
                var copy = new Dictionary<string, string>(p.Payload, StringComparer.Ordinal)
                {
                    ["brainId"] = brainId,
                };
                return p with { Payload = copy };
            }).ToArray()
            : [];
        return store.UpsertAsync(collection, stamped, ct);
    }

    public Task<QdrantHit[]> SearchAsync(
        string collection,
        float[] vector,
        QdrantFilter? filter = null,
        int limit = 10,
        CancellationToken ct = default)
    {
        RequireSameBrain();
        var pinned = (filter ?? new QdrantFilter()) with { BrainId = Id.Brain.Value };
        return store.SearchAsync(collection, vector, pinned, limit, ct);
    }

    public Task<QdrantPoint[]> ScrollAsync(string collection, int limit = 256, CancellationToken ct = default, QdrantFilter? filter = null)
    {
        RequireSameBrain();
        var pinned = (filter ?? new QdrantFilter()) with { BrainId = Id.Brain.Value };
        return store.ScrollAsync(collection, limit, ct, pinned);
    }

    public Task DeleteAsync(string collection, QdrantFilter filter, CancellationToken ct = default)
    {
        RequireSameBrain();
        var pinned = (filter ?? new QdrantFilter()) with { BrainId = Id.Brain.Value };
        return store.DeleteAsync(collection, pinned, ct);
    }
}
