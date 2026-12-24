using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;

namespace IntoChat.Software.Qdrant;

[GenerateSerializer, Immutable]
public sealed record VectorPoint(
    [property: Id(0)] string Id,
    [property: Id(1)] float[] Vector,
    [property: Id(2)] Dictionary<string, string>? Payload = null);

[GenerateSerializer, Immutable]
public sealed record VectorHit(
    [property: Id(0)] string Id,
    [property: Id(1)] float Score,
    [property: Id(2)] Dictionary<string, string>? Payload = null);

[GenerateSerializer, Immutable]
public sealed record VectorsIndexed(
    [property: Id(0)] string Collection,
    [property: Id(1)] int Count) : Signal;

[GenerateSerializer]
public sealed class QdrantState
{
    [Id(0)]
    public bool Initialized { get; set; }

    [Id(1)]
    public int Dimensions { get; set; }
}

public interface IQdrant : INeuron
{
    Task EnsureCollection(int dimensions, CancellationToken ct = default);
    Task Upsert(IReadOnlyList<VectorPoint> points, CancellationToken ct = default);

    [ReadOnly]
    Task<VectorHit[]> Search(float[] vector, int limit = 8, float minScore = 0.0f, CancellationToken ct = default);

    Task Delete(IReadOnlyList<string> ids, CancellationToken ct = default);
}

internal sealed record QdrantVectorConfig(int Size, string Distance);
internal sealed record QdrantCreateCollectionRequest(QdrantVectorConfig Vectors);
internal sealed record QdrantUpsertPoint(string Id, float[] Vector, Dictionary<string, string> Payload);
internal sealed record QdrantUpsertRequest(QdrantUpsertPoint[] Points);
internal sealed record QdrantSearchRequest(float[] Vector, int Limit, [property: JsonPropertyName("score_threshold")] float ScoreThreshold, [property: JsonPropertyName("with_payload")] bool WithPayload);
internal sealed record QdrantDeleteRequest(IReadOnlyList<string> Points);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(QdrantCreateCollectionRequest))]
[JsonSerializable(typeof(QdrantUpsertRequest))]
[JsonSerializable(typeof(QdrantSearchRequest))]
[JsonSerializable(typeof(QdrantDeleteRequest))]
internal sealed partial class QdrantJsonContext : JsonSerializerContext;

[GrainType("qdrant")]
public sealed class Qdrant(
    [PersistentState("state", BrainStorage.Store)] IPersistentState<QdrantState> state,
    [PersistentState("synapses", BrainStorage.Store)] IPersistentState<SynapseTable> synapses,
    IHttpClientFactory? httpClientFactory = null) : Neuron<QdrantState>(state, synapses), IQdrant
{
    private string CollectionName => $"{Id.Brain.Value}_{Id.Key}".Replace('/', '_');

    public async Task EnsureCollection(int dimensions, CancellationToken ct = default)
    {
        if (State.Initialized && State.Dimensions == dimensions) { return; }

        if (httpClientFactory is not null)
        {
            var client = httpClientFactory.CreateClient("qdrant");
            var body = new QdrantCreateCollectionRequest(new QdrantVectorConfig(dimensions, "Cosine"));
            using var response = await client.PutAsJsonAsync(
                $"/collections/{Uri.EscapeDataString(CollectionName)}",
                body,
                QdrantJsonContext.Default.QdrantCreateCollectionRequest,
                ct);
            response.EnsureSuccessStatusCode();
        }

        await Store(new QdrantState { Initialized = true, Dimensions = dimensions });
    }

    public async Task Upsert(IReadOnlyList<VectorPoint> points, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count == 0) { return; }

        if (httpClientFactory is not null)
        {
            var client = httpClientFactory.CreateClient("qdrant");
            var body = new QdrantUpsertRequest(
                points.Select(static p => new QdrantUpsertPoint(p.Id, p.Vector, p.Payload ?? [])).ToArray());
            using var response = await client.PutAsJsonAsync(
                $"/collections/{Uri.EscapeDataString(CollectionName)}/points?wait=true",
                body,
                QdrantJsonContext.Default.QdrantUpsertRequest,
                ct);
            response.EnsureSuccessStatusCode();
        }

        await Emit(new VectorsIndexed(CollectionName, points.Count), ct);
    }

    public async Task<VectorHit[]> Search(float[] vector, int limit = 8, float minScore = 0.0f, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(vector);
        if (httpClientFactory is null) { return []; }

        var client = httpClientFactory.CreateClient("qdrant");
        var body = new QdrantSearchRequest(vector, limit, minScore, WithPayload: true);
        using var response = await client.PostAsJsonAsync(
            $"/collections/{Uri.EscapeDataString(CollectionName)}/points/search",
            body,
            QdrantJsonContext.Default.QdrantSearchRequest,
            ct);
        response.EnsureSuccessStatusCode();

        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        if (!doc.RootElement.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var hits = new List<VectorHit>(result.GetArrayLength());
        foreach (var item in result.EnumerateArray())
        {
            var id = item.TryGetProperty("id", out var idProp) ? idProp.ToString() : string.Empty;
            var score = item.TryGetProperty("score", out var scoreProp) ? scoreProp.GetSingle() : 0f;
            Dictionary<string, string>? meta = null;
            if (item.TryGetProperty("payload", out var payloadProp) && payloadProp.ValueKind == JsonValueKind.Object)
            {
                meta = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var prop in payloadProp.EnumerateObject())
                {
                    meta[prop.Name] = prop.Value.ToString();
                }
            }

            hits.Add(new VectorHit(id, score, meta));
        }

        return [.. hits];
    }

    public async Task Delete(IReadOnlyList<string> ids, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0 || httpClientFactory is null) { return; }

        var client = httpClientFactory.CreateClient("qdrant");
        var body = new QdrantDeleteRequest(ids);
        using var response = await client.PostAsJsonAsync(
            $"/collections/{Uri.EscapeDataString(CollectionName)}/points/delete?wait=true",
            body,
            QdrantJsonContext.Default.QdrantDeleteRequest,
            ct);
        response.EnsureSuccessStatusCode();
    }
}
