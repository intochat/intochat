using IntoChat.Contracts;

namespace IntoChat.Modules.Infrastructure.Qdrant;

public sealed record QdrantPoint(
    Guid Id,
    float[] Vector,
    IReadOnlyDictionary<string, string> Payload);

public sealed record QdrantFilter(
    string? BrainId = null,
    string? Source = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    string? MemoryId = null);

public sealed record QdrantHit(
    Guid Id,
    float Score,
    IReadOnlyDictionary<string, string> Payload);

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IQdrant
{
    const string TypeName = "qdrant";
    const string DefaultKey = "default";

    Task EnsureCollectionAsync(string collection, int vectorSize, CancellationToken ct = default);

    Task UpsertAsync(string collection, QdrantPoint[] points, CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<QdrantHit[]> SearchAsync(
        string collection,
        float[] vector,
        QdrantFilter? filter = null,
        int limit = 10,
        CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<QdrantPoint[]> ScrollAsync(string collection, int limit = 256, CancellationToken ct = default, QdrantFilter? filter = null);

    Task DeleteAsync(string collection, QdrantFilter filter, CancellationToken ct = default)
        => Task.CompletedTask;
}
