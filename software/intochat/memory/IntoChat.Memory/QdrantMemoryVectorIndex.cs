using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using IntoChat.Capabilities.Http;
using Microsoft.Extensions.Options;

namespace IntoChat.Memory;

internal sealed record QdrantPointerHit(string MemoryId, double Score);

internal sealed class QdrantMemoryVectorIndex : IDisposable
{
    public const string CollectionName = "intochat_memory_pointers";

    private readonly string? _endpoint;
    private readonly HttpClient? _httpClient;
    private readonly bool _ownsHttpClient;
    private int _collectionEnsured;

    public QdrantMemoryVectorIndex(
        IOptions<MemoryOptions>? options = null,
        HttpClient? httpClient = null)
    {
        var opts = options?.Value ?? new MemoryOptions();
        _endpoint = string.IsNullOrWhiteSpace(opts.QdrantEndpoint) ? null : opts.QdrantEndpoint.TrimEnd('/');

        if (httpClient is not null)
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }
        else if (_endpoint is not null)
        {
            _httpClient = Egress.OwnedClient(EgressPolicy.LoopbackAllowed, EgressHost.OwnMachine);
            _httpClient.Timeout = TimeSpan.FromSeconds(5);
            _ownsHttpClient = true;
        }
    }

    public bool IsEnabled => _endpoint is not null && _httpClient is not null;

    public async Task<bool> UpsertPointerAsync(
        string brainId,
        string memoryId,
        string scopeId,
        MemoryKind kind,
        bool active,
        float[] vector,
        CancellationToken ct = default)
    {
        if (!IsEnabled || vector.Length != DeterministicMemoryEmbedder.Dimensions)
        {
            return false;
        }

        try
        {
            await EnsureCollectionAsync(ct);
            var point = new QdrantPointStruct(
                Id: ToPointUuid(brainId, memoryId),
                Vector: vector,
                Payload: new QdrantPointerPayload(memoryId, brainId, scopeId, kind.ToString(), active));
            var request = new QdrantUpsertRequest([point]);
            using var response = await _httpClient!.PutAsJsonAsync(
                $"{_endpoint}/collections/{CollectionName}/points",
                request,
                QdrantJsonContext.Default.QdrantUpsertRequest,
                ct);
            return response.IsSuccessStatusCode;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return false;
        }
    }

    public async Task<QdrantPointerHit[]> SearchPointersAsync(
        string brainId,
        string[] allowedScopes,
        float[] queryVector,
        int limit,
        bool includeInactive = false,
        CancellationToken ct = default)
    {
        if (!IsEnabled || queryVector.Length != DeterministicMemoryEmbedder.Dimensions)
        {
            return [];
        }

        try
        {
            var must = new List<QdrantFilterCondition>
            {
                new("brainId", new QdrantMatchValue(Value: brainId)),
            };
            if (!includeInactive)
            {
                must.Add(new("active", new QdrantMatchValue(Value: true)));
            }

            if (allowedScopes.Length > 0)
            {
                must.Add(new("scopeId", new QdrantMatchValue(Any: allowedScopes)));
            }

            var request = new QdrantSearchRequest(
                Vector: queryVector,
                Limit: Math.Clamp(limit, 1, 64),
                WithPayload: true,
                Filter: new QdrantFilter(must.ToArray()));
            using var response = await _httpClient!.PostAsJsonAsync(
                $"{_endpoint}/collections/{CollectionName}/points/search",
                request,
                QdrantJsonContext.Default.QdrantSearchRequest,
                ct);
            if (!response.IsSuccessStatusCode)
            {
                return [];
            }

            var body = await response.Content.ReadFromJsonAsync(QdrantJsonContext.Default.QdrantSearchResponse, ct);
            if (body?.Result is not { Length: > 0 })
            {
                return [];
            }

            return body.Result
                .Where(static r => !string.IsNullOrWhiteSpace(r.Payload?.MemoryId))
                .Select(static r => new QdrantPointerHit(r.Payload!.MemoryId, r.Score))
                .ToArray();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return [];
        }
    }

    public async Task<bool> DeletePointerAsync(string brainId, string memoryId, CancellationToken ct = default)
    {
        if (!IsEnabled)
        {
            return false;
        }

        try
        {
            var request = new QdrantDeleteRequest([ToPointUuid(brainId, memoryId)]);
            using var response = await _httpClient!.PostAsJsonAsync(
                $"{_endpoint}/collections/{CollectionName}/points/delete",
                request,
                QdrantJsonContext.Default.QdrantDeleteRequest,
                ct);
            return response.IsSuccessStatusCode;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return false;
        }
    }

    public static string ToPointUuid(string brainId, string memoryId)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes($"{brainId}\0{memoryId}"), hash);
        return new Guid(hash[..16]).ToString("D");
    }

    private async Task EnsureCollectionAsync(CancellationToken ct)
    {
        if (Interlocked.CompareExchange(ref _collectionEnsured, 1, 0) != 0)
        {
            return;
        }

        var request = new QdrantCreateCollectionRequest(new QdrantVectorParams(DeterministicMemoryEmbedder.Dimensions, "Cosine"));
        using var _ = await _httpClient!.PutAsJsonAsync(
            $"{_endpoint}/collections/{CollectionName}",
            request,
            QdrantJsonContext.Default.QdrantCreateCollectionRequest,
            ct);
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient?.Dispose();
        }
    }
}

internal sealed record QdrantCreateCollectionRequest([property: JsonPropertyName("vectors")] QdrantVectorParams Vectors);
internal sealed record QdrantVectorParams([property: JsonPropertyName("size")] int Size, [property: JsonPropertyName("distance")] string Distance);
internal sealed record QdrantUpsertRequest([property: JsonPropertyName("points")] QdrantPointStruct[] Points);
internal sealed record QdrantPointStruct(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("vector")] float[] Vector,
    [property: JsonPropertyName("payload")] QdrantPointerPayload Payload);
internal sealed record QdrantPointerPayload(
    [property: JsonPropertyName("memoryId")] string MemoryId,
    [property: JsonPropertyName("brainId")] string BrainId,
    [property: JsonPropertyName("scopeId")] string ScopeId,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("active")] bool Active);
internal sealed record QdrantSearchRequest(
    [property: JsonPropertyName("vector")] float[] Vector,
    [property: JsonPropertyName("limit")] int Limit,
    [property: JsonPropertyName("with_payload")] bool WithPayload,
    [property: JsonPropertyName("filter")] QdrantFilter Filter);
internal sealed record QdrantFilter([property: JsonPropertyName("must")] QdrantFilterCondition[] Must);
internal sealed record QdrantFilterCondition(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("match")] QdrantMatchValue Match);
internal sealed record QdrantMatchValue(
    [property: JsonPropertyName("value")] [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object? Value = null,
    [property: JsonPropertyName("any")] [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? Any = null);
internal sealed record QdrantSearchResponse([property: JsonPropertyName("result")] QdrantScoredPoint[]? Result);
internal sealed record QdrantScoredPoint(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("score")] double Score,
    [property: JsonPropertyName("payload")] QdrantPointerPayload? Payload);
internal sealed record QdrantDeleteRequest([property: JsonPropertyName("points")] string[] Points);

[JsonSerializable(typeof(QdrantCreateCollectionRequest))]
[JsonSerializable(typeof(QdrantUpsertRequest))]
[JsonSerializable(typeof(QdrantSearchRequest))]
[JsonSerializable(typeof(QdrantSearchResponse))]
[JsonSerializable(typeof(QdrantDeleteRequest))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(string))]
internal sealed partial class QdrantJsonContext : JsonSerializerContext;
