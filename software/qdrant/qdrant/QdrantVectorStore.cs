using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using IntoChat.State;

namespace IntoChat.Software.Qdrant.Qdrant;

public sealed class QdrantVectorStore(HttpClient http, string endpoint, string? apiKey = null) : IBrainVectorStore
{
    private readonly string _endpoint = endpoint.TrimEnd('/');
    private readonly ConcurrentDictionary<string, int> _ensuredCollections = new(StringComparer.Ordinal);

    public async ValueTask UpsertBatchAsync(
        BrainId brain,
        string collection,
        IReadOnlyList<VectorCompassEntry> entries,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);
        if (entries.Count == 0 || (entries[0].Vector?.Length ?? 0) is not (> 0 and var dim)) { return; }

        await EnsureCollectionAsync(collection, dim, ct).ConfigureAwait(false);
        var wirePoints = BuildWirePoints(brain, collection, entries);
        if (wirePoints.Length == 0) { return; }

        using var req = CreateRequest(
            HttpMethod.Put,
            $"{_endpoint}/collections/{Uri.EscapeDataString(collection)}/points?wait=true",
            JsonContent.Create(new QdrantUpsertPointsRequest(wirePoints), QdrantJsonContext.Default.QdrantUpsertPointsRequest));
        using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
        _ = resp.EnsureSuccessStatusCode();
    }

    public async ValueTask<IReadOnlyList<VectorCompassHit>> SearchTopKAsync(
        BrainId brain,
        string? collection,
        ReadOnlyMemory<float> queryVector,
        string? lexicalQuery,
        VectorCompassFilter? filter,
        int topK,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(collection) || queryVector.IsEmpty || topK <= 0) { return []; }

        var must = BuildFilterClauses(brain, filter);
        var body = new QdrantSearchRequest(queryVector.ToArray(), Math.Clamp(topK, 1, 100), true, new QdrantWireFilter(must));
        using var req = CreateRequest(
            HttpMethod.Post,
            $"{_endpoint}/collections/{Uri.EscapeDataString(collection)}/points/search",
            JsonContent.Create(body, QdrantJsonContext.Default.QdrantSearchRequest));
        using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound) { return []; }
        _ = resp.EnsureSuccessStatusCode();

        using var doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false), cancellationToken: ct).ConfigureAwait(false);
        return ParseHits(doc.RootElement, collection);
    }

    public async ValueTask InhibitEntryAsync(BrainId brain, string entryId, long inhibitedAtUnixMs, CancellationToken ct = default)
    {
        var filter = new QdrantWireFilter([
            new QdrantMustClause("brainId", Match: new QdrantMatchValue(brain.Value)),
            new QdrantMustClause("entryId", Match: new QdrantMatchValue(entryId)),
        ]);

        foreach (var collection in _ensuredCollections.Keys)
        {
            using var req = CreateRequest(
                HttpMethod.Post,
                $"{_endpoint}/collections/{Uri.EscapeDataString(collection)}/points/delete?wait=true",
                JsonContent.Create(new QdrantDeleteRequest(filter), QdrantJsonContext.Default.QdrantDeleteRequest));
            using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
            if (resp.StatusCode != HttpStatusCode.NotFound) { _ = resp.EnsureSuccessStatusCode(); }
        }
    }

    private async Task EnsureCollectionAsync(string collection, int vectorSize, CancellationToken ct)
    {
        if (_ensuredCollections.TryGetValue(collection, out var existing) && existing == vectorSize) { return; }

        var escaped = Uri.EscapeDataString(collection);
        using var checkReq = CreateRequest(HttpMethod.Get, $"{_endpoint}/collections/{escaped}");
        using var check = await http.SendAsync(checkReq, ct).ConfigureAwait(false);
        if (!check.IsSuccessStatusCode)
        {
            var payload = new QdrantCreateCollectionRequest(new QdrantVectorParams(vectorSize, "Cosine"));
            using var putReq = CreateRequest(HttpMethod.Put, $"{_endpoint}/collections/{escaped}",
                JsonContent.Create(payload, QdrantJsonContext.Default.QdrantCreateCollectionRequest));
            using var create = await http.SendAsync(putReq, ct).ConfigureAwait(false);
            _ = create.EnsureSuccessStatusCode();
        }

        await EnsureIndexesAsync(escaped, ct).ConfigureAwait(false);
        _ensuredCollections[collection] = vectorSize;
    }

    private async Task EnsureIndexesAsync(string escapedCollection, CancellationToken ct)
    {
        using var tenantReq = CreateRequest(HttpMethod.Put, $"{_endpoint}/collections/{escapedCollection}/index?wait=true",
            JsonContent.Create(new QdrantCreateIndexTenantRequest("brainId", new QdrantTenantFieldSchema("keyword", true)), QdrantJsonContext.Default.QdrantCreateIndexTenantRequest));
        using var _ = await http.SendAsync(tenantReq, ct).ConfigureAwait(false);

        foreach (var (field, schema) in new[] { ("entryId", "keyword"), ("kind", "keyword"), ("occurredAtMs", "integer") })
        {
            using var idxReq = CreateRequest(HttpMethod.Put, $"{_endpoint}/collections/{escapedCollection}/index?wait=true",
                JsonContent.Create(new QdrantCreateIndexKeywordRequest(field, schema), QdrantJsonContext.Default.QdrantCreateIndexKeywordRequest));
            using var idxResp = await http.SendAsync(idxReq, ct).ConfigureAwait(false);
        }
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string url, HttpContent? content = null)
    {
        var req = new HttpRequestMessage(method, url) { Content = content };
        if (!string.IsNullOrWhiteSpace(apiKey)) { _ = req.Headers.TryAddWithoutValidation("api-key", apiKey); }
        return req;
    }

    private static QdrantWirePoint[] BuildWirePoints(BrainId brain, string collection, IReadOnlyList<VectorCompassEntry> entries)
    {
        var list = new List<QdrantWirePoint>(entries.Count);
        foreach (var e in entries)
        {
            if (e.Vector is not { Length: > 0 }) { continue; }
            var payload = new Dictionary<string, JsonElement>(4, StringComparer.Ordinal)
            {
                ["brainId"] = JsonSerializer.SerializeToElement(brain.Value, QdrantJsonContext.Default.String),
                ["entryId"] = JsonSerializer.SerializeToElement(e.EntryId, QdrantJsonContext.Default.String),
                ["kind"] = JsonSerializer.SerializeToElement(e.Kind, QdrantJsonContext.Default.String),
                ["occurredAtMs"] = JsonSerializer.SerializeToElement(e.OccurredAtUnixMs, QdrantJsonContext.Default.Int64),
            };
            list.Add(new QdrantWirePoint(DeterministicPointGuid(brain.Value, collection, e.EntryId).ToString("D"), e.Vector, payload));
        }

        return [.. list];
    }

    private static QdrantMustClause[] BuildFilterClauses(BrainId brain, VectorCompassFilter? filter)
    {
        var must = new List<QdrantMustClause>(3) { new("brainId", Match: new QdrantMatchValue(brain.Value)) };
        if (!string.IsNullOrWhiteSpace(filter?.Kind)) { must.Add(new("kind", Match: new QdrantMatchValue(filter.Kind))); }
        if (filter?.FromUnixMs is not null || filter?.ToUnixMs is not null)
        {
            must.Add(new("occurredAtMs", Range: new QdrantRangeValue(filter.FromUnixMs, filter.ToUnixMs)));
        }

        return [.. must];
    }

    private static VectorCompassHit[] ParseHits(JsonElement root, string collection)
    {
        if (!root.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Array) { return []; }
        var hits = new List<VectorCompassHit>();
        foreach (var item in result.EnumerateArray())
        {
            var payload = item.TryGetProperty("payload", out var p) && p.ValueKind == JsonValueKind.Object ? p : default;
            var entryId = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("entryId", out var eid) ? eid.GetString() ?? string.Empty : string.Empty;
            var kind = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("kind", out var k) ? k.GetString() ?? "memory" : "memory";
            var occurredAtMs = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("occurredAtMs", out var ts) && ts.TryGetInt64(out var v) ? v : 0L;
            var score = item.TryGetProperty("score", out var s) ? s.GetSingle() : 0f;
            hits.Add(new VectorCompassHit(entryId, collection, kind, string.Empty, string.Empty, score, occurredAtMs));
        }

        return [.. hits];
    }

    private static Guid DeterministicPointGuid(string brainId, string collection, string entryId)
    {
        Span<byte> hash = stackalloc byte[32];
        _ = SHA256.HashData(Encoding.UTF8.GetBytes($"{brainId}:{collection}:{entryId}"), hash);
        return new Guid(hash[..16]);
    }
}
