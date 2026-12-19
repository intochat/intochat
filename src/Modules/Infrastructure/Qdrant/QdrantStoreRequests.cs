using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Infrastructure.Qdrant;

internal static partial class QdrantStoreRequests
{
    public static string BuildUrl(string? endpoint, string relativePath)
        => string.IsNullOrWhiteSpace(endpoint) ? relativePath : $"{endpoint.TrimEnd('/')}{relativePath}";

    public static HttpRequestMessage CreateRequest(HttpMethod method, string url, string? apiKey, HttpContent? content = null)
    {
        var req = new HttpRequestMessage(method, url) { Content = content };
        if (!string.IsNullOrWhiteSpace(apiKey)) { req.Headers.TryAddWithoutValidation("api-key", apiKey); }
        return req;
    }

    public static async Task EnsureCollectionAsync(
        HttpClient http, string? endpoint, string? apiKey, ILogger logger, string collection, int vectorSize, CancellationToken ct)
    {
        var escaped = Uri.EscapeDataString(collection);
        using var checkReq = CreateRequest(HttpMethod.Get, BuildUrl(endpoint, $"/collections/{escaped}"), apiKey);
        using var check = await http.SendAsync(checkReq, ct).ConfigureAwait(false);
        if (!check.IsSuccessStatusCode)
        {
            var payload = new QdrantCreateCollectionRequest(new QdrantVectorParams(vectorSize, "Cosine"));
            using var putReq = CreateRequest(HttpMethod.Put, BuildUrl(endpoint, $"/collections/{escaped}"), apiKey,
                JsonContent.Create(payload, InfrastructureJsonContext.Default.QdrantCreateCollectionRequest));
            using var create = await http.SendAsync(putReq, ct).ConfigureAwait(false);
            create.EnsureSuccessStatusCode();
        }
        else if (vectorSize > 0 && await TryReadVectorSizeAsync(check, logger, ct).ConfigureAwait(false) is { } actualSize && actualSize != vectorSize)
        {
            throw new InvalidOperationException($"Qdrant collection '{collection}' has vector dimension {actualSize}, which does not match expected dimension {vectorSize}.");
        }
        await EnsureCollectionIndexesAsync(http, endpoint, apiKey, logger, escaped, ct).ConfigureAwait(false);
    }

    private static async Task EnsureCollectionIndexesAsync(
        HttpClient http, string? endpoint, string? apiKey, ILogger logger, string escapedCollection, CancellationToken ct)
    {
        await TryCreateIndexAsync(http, endpoint, apiKey, logger, escapedCollection, "brainId",
            JsonContent.Create(new QdrantCreateIndexTenantRequest("brainId", new QdrantTenantFieldSchema("keyword", true)), InfrastructureJsonContext.Default.QdrantCreateIndexTenantRequest), ct).ConfigureAwait(false);
        foreach (var (field, schema) in new[] { ("memoryId", "keyword"), ("occurredAtMs", "integer"), ("conversationId", "keyword"), ("kind", "keyword") })
        {
            await TryCreateIndexAsync(http, endpoint, apiKey, logger, escapedCollection, field,
                JsonContent.Create(new QdrantCreateIndexKeywordRequest(field, schema), InfrastructureJsonContext.Default.QdrantCreateIndexKeywordRequest), ct).ConfigureAwait(false);
        }
    }

    private static async Task TryCreateIndexAsync(
        HttpClient http, string? endpoint, string? apiKey, ILogger logger, string escapedCollection, string fieldName, JsonContent content, CancellationToken ct)
    {
        try
        {
            using var req = CreateRequest(HttpMethod.Put, BuildUrl(endpoint, $"/collections/{escapedCollection}/index?wait=true"), apiKey, content);
            using var _ = await http.SendAsync(req, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { DebugIndexSkipped(logger, fieldName, ex.Message, ex); }
    }

    private static async Task<int?> TryReadVectorSizeAsync(HttpResponseMessage response, ILogger logger, CancellationToken ct)
    {
        try
        {
            var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(json)) { return null; }
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("result", out var r) && r.TryGetProperty("config", out var c)
                && c.TryGetProperty("params", out var p) && p.TryGetProperty("vectors", out var v)
                && v.ValueKind == JsonValueKind.Object && v.TryGetProperty("size", out var s) && s.TryGetInt32(out var size) && size > 0)
            {
                return size;
            }
        }
        catch (JsonException ex) { DebugSchemaParseSkipped(logger, ex.Message, ex); }
        return null;
    }

    public static async Task UpsertAsync(
        HttpClient http, string? endpoint, string? apiKey, string collection, QdrantPoint[] points, CancellationToken ct)
    {
        var body = new QdrantUpsertPointsRequest(points.Select(static p => new QdrantWirePoint(p.Id.ToString("D"), p.Vector, BuildJsonPayload(p.Payload))).ToArray());
        using var req = CreateRequest(HttpMethod.Put, BuildUrl(endpoint, $"/collections/{Uri.EscapeDataString(collection)}/points?wait=true"), apiKey,
            JsonContent.Create(body, InfrastructureJsonContext.Default.QdrantUpsertPointsRequest));
        using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
    }

    public static async Task<QdrantHit[]> SearchAsync(
        HttpClient http, string? endpoint, string? apiKey, string collection, float[] vector, QdrantFilter? filter, int limit, CancellationToken ct)
    {
        var must = BuildMustClauses(filter);
        var body = new QdrantSearchRequest(vector, limit, true, must.Count > 0 ? new QdrantWireFilter([.. must]) : null);
        using var req = CreateRequest(HttpMethod.Post, BuildUrl(endpoint, $"/collections/{Uri.EscapeDataString(collection)}/points/search"), apiKey,
            JsonContent.Create(body, InfrastructureJsonContext.Default.QdrantSearchRequest));
        using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound) { return []; }
        resp.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false), cancellationToken: ct).ConfigureAwait(false);
        if (!doc.RootElement.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Array) { return []; }
        return result.EnumerateArray()
            .Select(static item => new QdrantHit(Guid.TryParse(item.GetProperty("id").GetString(), out var g) ? g : Guid.Empty,
                item.TryGetProperty("score", out var s) ? s.GetSingle() : 0f, ReadPayload(item)))
            .Where(h => QdrantStore.MatchesDateWindow(h.Payload, filter))
            .ToArray();
    }

    public static async Task<QdrantPoint[]> ScrollAsync(
        HttpClient http, string? endpoint, string? apiKey, string collection, QdrantFilter? filter, int limit, CancellationToken ct)
    {
        var must = BuildMustClauses(filter);
        var body = new QdrantScrollRequest(limit, true, true, must.Count > 0 ? new QdrantWireFilter([.. must]) : null);
        using var req = CreateRequest(HttpMethod.Post, BuildUrl(endpoint, $"/collections/{Uri.EscapeDataString(collection)}/points/scroll"), apiKey,
            JsonContent.Create(body, InfrastructureJsonContext.Default.QdrantScrollRequest));
        using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound) { return []; }
        resp.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false), cancellationToken: ct).ConfigureAwait(false);
        if (!doc.RootElement.TryGetProperty("result", out var r) || !r.TryGetProperty("points", out var pts) || pts.ValueKind != JsonValueKind.Array) { return []; }
        return pts.EnumerateArray().Select(static item => new QdrantPoint(
            Guid.TryParse(item.GetProperty("id").GetString(), out var g) ? g : Guid.Empty,
            item.TryGetProperty("vector", out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Select(static x => x.GetSingle()).ToArray() : [],
            ReadPayload(item))).ToArray();
    }

    public static async Task DeleteAsync(
        HttpClient http, string? endpoint, string? apiKey, string collection, QdrantFilter filter, CancellationToken ct)
    {
        var must = BuildMustClauses(filter);
        if (must.Count == 0) { return; }
        using var req = CreateRequest(HttpMethod.Post, BuildUrl(endpoint, $"/collections/{Uri.EscapeDataString(collection)}/points/delete?wait=true"), apiKey,
            JsonContent.Create(new QdrantDeleteRequest(new QdrantWireFilter([.. must])), InfrastructureJsonContext.Default.QdrantDeleteRequest));
        using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
        if (resp.StatusCode != HttpStatusCode.NotFound) { resp.EnsureSuccessStatusCode(); }
    }

    private static List<QdrantMustClause> BuildMustClauses(QdrantFilter? filter)
    {
        var must = new List<QdrantMustClause>();
        if (!string.IsNullOrWhiteSpace(filter?.BrainId)) { must.Add(new QdrantMustClause("brainId", Match: new QdrantMatchValue(filter.BrainId))); }
        if (!string.IsNullOrWhiteSpace(filter?.MemoryId)) { must.Add(new QdrantMustClause("memoryId", Match: new QdrantMatchValue(filter.MemoryId))); }
        if (!string.IsNullOrWhiteSpace(filter?.Source)) { must.Add(new QdrantMustClause("source", Match: new QdrantMatchValue(filter.Source))); }
        if (filter?.From is not null || filter?.To is not null)
        {
            must.Add(new QdrantMustClause("occurredAtMs", Range: new QdrantRangeValue(filter.From?.ToUnixTimeMilliseconds(), filter.To?.ToUnixTimeMilliseconds())));
        }
        return must;
    }

    private static Dictionary<string, JsonElement> BuildJsonPayload(IReadOnlyDictionary<string, string> payload)
    {
        var dict = new Dictionary<string, JsonElement>(payload.Count + 1, StringComparer.Ordinal);
        foreach (var (k, v) in payload)
        {
            dict[k] = string.Equals(k, "occurredAtMs", StringComparison.Ordinal) && long.TryParse(v, out var ms)
                ? JsonSerializer.SerializeToElement(ms, InfrastructureJsonContext.Default.Int64)
                : JsonSerializer.SerializeToElement(v, InfrastructureJsonContext.Default.String);
        }
        if (!dict.ContainsKey("occurredAtMs") && payload.TryGetValue("occurredAt", out var rawTs) && DateTimeOffset.TryParse(rawTs, out var dto))
        {
            dict["occurredAtMs"] = JsonSerializer.SerializeToElement(dto.ToUnixTimeMilliseconds(), InfrastructureJsonContext.Default.Int64);
        }
        return dict;
    }

    private static Dictionary<string, string> ReadPayload(JsonElement item)
    {
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        if (item.TryGetProperty("payload", out var payload) && payload.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in payload.EnumerateObject())
            {
                dict[prop.Name] = prop.Value.ValueKind == JsonValueKind.String ? prop.Value.GetString() ?? string.Empty : prop.Value.ToString();
            }
        }
        return dict;
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Qdrant index ensure skipped for '{FieldName}': {Message}")]
    private static partial void DebugIndexSkipped(ILogger logger, string fieldName, string message, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Ignoring non-JSON Qdrant collection schema payload: {Message}")]
    private static partial void DebugSchemaParseSkipped(ILogger logger, string message, Exception exception);
}
