using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.Infrastructure.Qdrant;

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
            ? points.Select(p => p with { Payload = new Dictionary<string, string>(p.Payload, StringComparer.Ordinal) { ["brainId"] = brainId } }).ToArray()
            : [];
        return store.UpsertAsync(collection, stamped, ct);
    }

    public Task<QdrantHit[]> SearchAsync(
        string collection, float[] vector, QdrantFilter? filter = null, int limit = 10, CancellationToken ct = default)
    {
        RequireSameBrain();
        return store.SearchAsync(collection, vector, (filter ?? new QdrantFilter()) with { BrainId = Id.Brain.Value }, limit, ct);
    }

    public Task<QdrantPoint[]> ScrollAsync(string collection, int limit = 256, CancellationToken ct = default, QdrantFilter? filter = null)
    {
        RequireSameBrain();
        return store.ScrollAsync(collection, limit, ct, (filter ?? new QdrantFilter()) with { BrainId = Id.Brain.Value });
    }

    public Task DeleteAsync(string collection, QdrantFilter filter, CancellationToken ct = default)
    {
        RequireSameBrain();
        return store.DeleteAsync(collection, (filter ?? new QdrantFilter()) with { BrainId = Id.Brain.Value }, ct);
    }
}
