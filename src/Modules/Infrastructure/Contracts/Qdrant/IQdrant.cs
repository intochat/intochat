using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Infrastructure.Qdrant;

/// <summary>A single vector point with structured payload stored in Qdrant.</summary>
public sealed record QdrantPoint(
    Guid Id,
    float[] Vector,
    IReadOnlyDictionary<string, string> Payload);

/// <summary>Optional payload filter for Qdrant vector search.</summary>
public sealed record QdrantFilter(
    string? BrainId = null,
    string? Source = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    string? MemoryId = null);

/// <summary>A ranked vector search hit returned by Qdrant.</summary>
public sealed record QdrantHit(
    Guid Id,
    float Score,
    IReadOnlyDictionary<string, string> Payload);

/// <summary>Typed neuron contract for Qdrant vector storage, search, and full-collection scroll/migration.</summary>
[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IQdrant
{
    const string TypeName = "qdrant";
    const string DefaultKey = "default";

    Task EnsureCollectionAsync(string collection, int vectorSize, CancellationToken ct = default);

    Task UpsertAsync(string collection, QdrantPoint[] points, CancellationToken ct = default);

    [ReadOnlyCall, Interleaves]
    Task<QdrantHit[]> SearchAsync(
        string collection,
        float[] vector,
        QdrantFilter? filter = null,
        int limit = 10,
        CancellationToken ct = default);

    /// <summary>Streams points in a collection (optionally filtered by tenant <c>BrainId</c> / source / date window) for backup or migration.</summary>
    [ReadOnlyCall, Interleaves]
    Task<QdrantPoint[]> ScrollAsync(string collection, int limit = 256, CancellationToken ct = default, QdrantFilter? filter = null);

    /// <summary>Deletes vector points matching <paramref name="filter"/> (such as all index pointers for a forgotten <c>MemoryId</c>).</summary>
    Task DeleteAsync(string collection, QdrantFilter filter, CancellationToken ct = default)
        => Task.CompletedTask;
}
