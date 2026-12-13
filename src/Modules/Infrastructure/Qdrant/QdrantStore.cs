using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Infrastructure.Qdrant;

internal static class QdrantTelemetry
{
    public const string SourceName = "IntoChat.Qdrant";
    public static readonly ActivitySource Source = new(SourceName);
}

/// <summary>
/// Backing Qdrant store shared by <see cref="QdrantNeuron"/> and hybrid vector memory.
/// Uses the Aspire-injected Qdrant HTTP endpoint when configured
/// (<c>ConnectionStrings:qdrant</c> / <c>Qdrant:Endpoint</c> / <c>QDRANT_URL</c>),
/// and falls back to an in-memory cosine-similarity store for isolated unit tests and zero-Docker runs.
/// </summary>
internal sealed class QdrantStore : IQdrant
{
    private readonly string? _endpoint;
    private readonly string? _apiKey;
    private readonly HttpClient? _http;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, QdrantPoint>> _inMemory = new(StringComparer.Ordinal);

    public QdrantStore(IConfiguration? configuration = null, HttpClient? httpClient = null, ILogger<QdrantStore>? logger = null)
    {
        _logger = (ILogger?)logger ?? NullLogger<QdrantStore>.Instance;
        _endpoint = ResolveEndpoint(configuration);
        _apiKey = ResolveApiKey(configuration);
        if (!string.IsNullOrWhiteSpace(_endpoint))
        {
            _http = httpClient ?? new HttpClient { BaseAddress = new Uri(_endpoint, UriKind.Absolute), Timeout = TimeSpan.FromSeconds(30) };
            if (!string.IsNullOrWhiteSpace(_apiKey) && !_http.DefaultRequestHeaders.Contains("api-key"))
            {
                _http.DefaultRequestHeaders.Add("api-key", _apiKey);
            }
        }
        else if (httpClient is not null && httpClient.BaseAddress is not null)
        {
            _http = httpClient;
            _endpoint = httpClient.BaseAddress.ToString();
        }
    }

    /// <summary>True when a remote Qdrant HTTP endpoint is configured.</summary>
    public bool IsRemoteConfigured => _http is not null;

    public async Task EnsureCollectionAsync(string collection, int vectorSize, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);
        if (_http is null)
        {
            _inMemory.GetOrAdd(collection, static _ => new ConcurrentDictionary<Guid, QdrantPoint>());
            return;
        }

        var escaped = Uri.EscapeDataString(collection);
        using var check = await _http.GetAsync($"/collections/{escaped}", ct).ConfigureAwait(false);
        if (!check.IsSuccessStatusCode)
        {
            var payload = new QdrantCreateCollectionRequest(new QdrantVectorParams(vectorSize, "Cosine"));
            using var create = await _http.PutAsJsonAsync($"/collections/{escaped}", payload, InfrastructureJsonContext.Default.QdrantCreateCollectionRequest, ct).ConfigureAwait(false);
            create.EnsureSuccessStatusCode();
        }
        else if (vectorSize > 0)
        {
            var existingSize = await TryReadCollectionVectorSizeAsync(check, ct).ConfigureAwait(false);
            if (existingSize is { } actualSize && actualSize != vectorSize)
            {
                throw new InvalidOperationException(
                    $"Qdrant collection '{collection}' has vector dimension {actualSize}, which does not match expected dimension {vectorSize}.");
            }
        }

        // Ensure multi-tenant keyword index on brainId (is_tenant = true) and integer range index on occurredAtMs.
        await TryEnsureTenantPayloadIndexAsync(escaped, "brainId", new QdrantTenantFieldSchema("keyword", true), ct).ConfigureAwait(false);
        await TryEnsureKeywordPayloadIndexAsync(escaped, "memoryId", "keyword", ct).ConfigureAwait(false);
        await TryEnsureKeywordPayloadIndexAsync(escaped, "occurredAtMs", "integer", ct).ConfigureAwait(false);
        await TryEnsureKeywordPayloadIndexAsync(escaped, "conversationId", "keyword", ct).ConfigureAwait(false);
        await TryEnsureKeywordPayloadIndexAsync(escaped, "kind", "keyword", ct).ConfigureAwait(false);
    }

    internal async Task<(bool Reachable, string Detail)> ProbeHealthAsync(CancellationToken ct = default)
    {
        if (_http is null)
        {
            return (true, "Qdrant remote endpoint is not configured (using in-process memory index).");
        }

        try
        {
            using var resp = await _http.GetAsync("/collections", ct).ConfigureAwait(false);
            if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return (false, $"Qdrant '{_endpoint}' rejected API key ({(int)resp.StatusCode}).");
            }

            return resp.IsSuccessStatusCode
                ? (true, $"Qdrant '{_endpoint}' reachable.")
                : (false, $"Qdrant '{_endpoint}' returned HTTP {(int)resp.StatusCode}.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Qdrant '{Endpoint}' health check unreachable: {Message}", _endpoint, ex.Message);
            return (false, $"Qdrant '{_endpoint}' unreachable: {ex.Message}");
        }
    }

    private async Task<int?> TryReadCollectionVectorSizeAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(json)) { return null; }
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("result", out var result)
                && result.TryGetProperty("config", out var config)
                && config.TryGetProperty("params", out var @params)
                && @params.TryGetProperty("vectors", out var vectors)
                && vectors.ValueKind == JsonValueKind.Object
                && vectors.TryGetProperty("size", out var sizeProp)
                && sizeProp.TryGetInt32(out var parsedSize)
                && parsedSize > 0)
            {
                return parsedSize;
            }
        }
        catch (JsonException ex)
        {
            _logger.LogDebug(ex, "Ignoring non-JSON Qdrant collection schema payload: {Message}", ex.Message);
        }

        return null;
    }

    private async Task TryEnsureTenantPayloadIndexAsync(string escapedCollection, string fieldName, QdrantTenantFieldSchema fieldSchema, CancellationToken ct)
    {
        if (_http is null) { return; }
        try
        {
            var body = new QdrantCreateIndexTenantRequest(fieldName, fieldSchema);
            using var resp = await _http.PutAsJsonAsync($"/collections/{escapedCollection}/index?wait=true", body, InfrastructureJsonContext.Default.QdrantCreateIndexTenantRequest, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Qdrant index ensure skipped for '{FieldName}': {Message}", fieldName, ex.Message);
        }
    }

    private async Task TryEnsureKeywordPayloadIndexAsync(string escapedCollection, string fieldName, string fieldSchema, CancellationToken ct)
    {
        if (_http is null) { return; }
        try
        {
            var body = new QdrantCreateIndexKeywordRequest(fieldName, fieldSchema);
            using var resp = await _http.PutAsJsonAsync($"/collections/{escapedCollection}/index?wait=true", body, InfrastructureJsonContext.Default.QdrantCreateIndexKeywordRequest, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Qdrant index ensure skipped for '{FieldName}': {Message}", fieldName, ex.Message);
        }
    }

    public async Task UpsertAsync(string collection, QdrantPoint[] points, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);
        if (points is null || points.Length == 0) { return; }

        using var activity = QdrantTelemetry.Source.StartActivity("qdrant.upsert", ActivityKind.Client);
        activity?.SetTag("db.system", "qdrant");
        activity?.SetTag("db.collection.name", collection);
        activity?.SetTag("qdrant.points_count", points.Length);

        if (_http is null)
        {
            var bucket = _inMemory.GetOrAdd(collection, static _ => new ConcurrentDictionary<Guid, QdrantPoint>());
            foreach (var p in points)
            {
                bucket[p.Id] = p;
            }
            return;
        }

        var body = new QdrantUpsertPointsRequest(
            points.Select(static p => new QdrantWirePoint(
                p.Id.ToString("D"),
                p.Vector,
                BuildJsonPayload(p.Payload))).ToArray());
        using var resp = await _http.PutAsJsonAsync($"/collections/{Uri.EscapeDataString(collection)}/points?wait=true", body, InfrastructureJsonContext.Default.QdrantUpsertPointsRequest, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
    }

    public async Task<QdrantHit[]> SearchAsync(
        string collection,
        float[] vector,
        QdrantFilter? filter = null,
        int limit = 10,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);
        var capped = Math.Clamp(limit, 1, 100);

        using var activity = QdrantTelemetry.Source.StartActivity("qdrant.search", ActivityKind.Client);
        activity?.SetTag("db.system", "qdrant");
        activity?.SetTag("db.collection.name", collection);
        activity?.SetTag("qdrant.limit", capped);

        if (_http is null)
        {
            if (!_inMemory.TryGetValue(collection, out var bucket)) { return []; }
            return bucket.Values
                .Where(p => MatchesFilter(p, filter))
                .Select(p => new QdrantHit(p.Id, Cosine(vector, p.Vector), p.Payload))
                .OrderByDescending(static h => h.Score)
                .Take(capped)
                .ToArray();
        }

        var must = BuildMustClauses(filter);

        var body = new QdrantSearchRequest(
            vector,
            capped,
            true,
            must.Count > 0 ? new QdrantWireFilter([.. must]) : null);
        using var resp = await _http.PostAsJsonAsync($"/collections/{Uri.EscapeDataString(collection)}/points/search", body, InfrastructureJsonContext.Default.QdrantSearchRequest, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound) { return []; }
        resp.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false), cancellationToken: ct).ConfigureAwait(false);
        if (!doc.RootElement.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var hits = new List<QdrantHit>();
        foreach (var item in result.EnumerateArray())
        {
            var id = Guid.TryParse(item.GetProperty("id").GetString(), out var g) ? g : Guid.Empty;
            var score = item.TryGetProperty("score", out var s) ? s.GetSingle() : 0f;
            var payload = ReadPayload(item);
            if (!MatchesDateWindow(payload, filter)) { continue; }
            hits.Add(new QdrantHit(id, score, payload));
        }
        return [.. hits];
    }

    public async Task<QdrantPoint[]> ScrollAsync(string collection, int limit = 256, CancellationToken ct = default, QdrantFilter? filter = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);
        var capped = Math.Clamp(limit, 1, 1024);

        if (_http is null)
        {
            return _inMemory.TryGetValue(collection, out var bucket)
                ? bucket.Values.Where(p => MatchesFilter(p, filter)).Take(capped).ToArray()
                : [];
        }

        var must = BuildMustClauses(filter);
        var body = new QdrantScrollRequest(
            capped,
            true,
            true,
            must.Count > 0 ? new QdrantWireFilter([.. must]) : null);
        using var resp = await _http.PostAsJsonAsync($"/collections/{Uri.EscapeDataString(collection)}/points/scroll", body, InfrastructureJsonContext.Default.QdrantScrollRequest, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound) { return []; }
        resp.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false), cancellationToken: ct).ConfigureAwait(false);
        if (!doc.RootElement.TryGetProperty("result", out var result)
            || !result.TryGetProperty("points", out var pts)
            || pts.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<QdrantPoint>();
        foreach (var item in pts.EnumerateArray())
        {
            var id = Guid.TryParse(item.GetProperty("id").GetString(), out var g) ? g : Guid.Empty;
            var vec = item.TryGetProperty("vector", out var v) && v.ValueKind == JsonValueKind.Array
                ? v.EnumerateArray().Select(static x => x.GetSingle()).ToArray()
                : [];
            list.Add(new QdrantPoint(id, vec, ReadPayload(item)));
        }
        return [.. list];
    }

    public async Task DeleteAsync(string collection, QdrantFilter filter, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);
        ArgumentNullException.ThrowIfNull(filter);

        if (_http is null)
        {
            if (!_inMemory.TryGetValue(collection, out var bucket)) { return; }
            foreach (var kv in bucket)
            {
                if (MatchesFilter(kv.Value, filter))
                {
                    bucket.TryRemove(kv.Key, out _);
                }
            }
            return;
        }

        var must = BuildMustClauses(filter);
        if (must.Count == 0) { return; }

        var body = new QdrantDeleteRequest(new QdrantWireFilter([.. must]));
        using var resp = await _http.PostAsJsonAsync(
            $"/collections/{Uri.EscapeDataString(collection)}/points/delete?wait=true",
            body,
            InfrastructureJsonContext.Default.QdrantDeleteRequest,
            ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound) { return; }
        resp.EnsureSuccessStatusCode();
    }

    private static List<QdrantMustClause> BuildMustClauses(QdrantFilter? filter)
    {
        var must = new List<QdrantMustClause>();
        if (!string.IsNullOrWhiteSpace(filter?.BrainId))
        {
            must.Add(new QdrantMustClause("brainId", Match: new QdrantMatchValue(filter.BrainId)));
        }
        if (!string.IsNullOrWhiteSpace(filter?.MemoryId))
        {
            must.Add(new QdrantMustClause("memoryId", Match: new QdrantMatchValue(filter.MemoryId)));
        }
        if (!string.IsNullOrWhiteSpace(filter?.Source))
        {
            must.Add(new QdrantMustClause("source", Match: new QdrantMatchValue(filter.Source)));
        }
        if (filter?.From is not null || filter?.To is not null)
        {
            must.Add(new QdrantMustClause(
                "occurredAtMs",
                Range: new QdrantRangeValue(
                    filter.From?.ToUnixTimeMilliseconds(),
                    filter.To?.ToUnixTimeMilliseconds())));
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
        if (!dict.ContainsKey("occurredAtMs")
            && payload.TryGetValue("occurredAt", out var rawTs)
            && DateTimeOffset.TryParse(rawTs, out var dto))
        {
            dict["occurredAtMs"] = JsonSerializer.SerializeToElement(dto.ToUnixTimeMilliseconds(), InfrastructureJsonContext.Default.Int64);
        }
        return dict;
    }

    private static bool MatchesFilter(QdrantPoint point, QdrantFilter? filter)
    {
        if (filter is null) { return true; }
        if (!string.IsNullOrWhiteSpace(filter.BrainId)
            && (!point.Payload.TryGetValue("brainId", out var b) || !string.Equals(b, filter.BrainId, StringComparison.Ordinal)))
        {
            return false;
        }
        if (!string.IsNullOrWhiteSpace(filter.MemoryId)
            && (!point.Payload.TryGetValue("memoryId", out var m) || !string.Equals(m, filter.MemoryId, StringComparison.Ordinal)))
        {
            return false;
        }
        if (!string.IsNullOrWhiteSpace(filter.Source)
            && (!point.Payload.TryGetValue("source", out var s) || !string.Equals(s, filter.Source, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }
        return MatchesDateWindow(point.Payload, filter);
    }

    private static bool MatchesDateWindow(IReadOnlyDictionary<string, string> payload, QdrantFilter? filter)
    {
        if (filter is null || (filter.From is null && filter.To is null)) { return true; }
        if (!payload.TryGetValue("occurredAt", out var raw) || !DateTimeOffset.TryParse(raw, out var ts))
        {
            return false;
        }
        if (filter.From is not null && ts < filter.From.Value) { return false; }
        if (filter.To is not null && ts > filter.To.Value) { return false; }
        return true;
    }

    private static Dictionary<string, string> ReadPayload(JsonElement item)
    {
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        if (item.TryGetProperty("payload", out var payload) && payload.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in payload.EnumerateObject())
            {
                dict[prop.Name] = prop.Value.ValueKind == JsonValueKind.String
                    ? prop.Value.GetString() ?? string.Empty
                    : prop.Value.ToString();
            }
        }
        return dict;
    }

    private static float Cosine(float[] a, float[] b)
    {
        if (a.Length == 0 || a.Length != b.Length) { return 0f; }
        double dot = 0, normA = 0, normB = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            normA += a[i] * a[i];
            normB += b[i] * b[i];
        }
        var denom = Math.Sqrt(normA) * Math.Sqrt(normB);
        return denom > 0 ? (float)(dot / denom) : 0f;
    }

    internal static string? ResolveEndpoint(IConfiguration? configuration)
    {
        var raw = configuration?.GetConnectionString("qdrant")
            ?? configuration?["Qdrant:Endpoint"]
            ?? Environment.GetEnvironmentVariable("QDRANT_URL");
        if (string.IsNullOrWhiteSpace(raw)) { return null; }
        foreach (var part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.StartsWith("Endpoint=", StringComparison.OrdinalIgnoreCase))
            {
                return part["Endpoint=".Length..].Trim();
            }
        }
        return raw.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? raw.Trim() : null;
    }

    private static string? ResolveApiKey(IConfiguration? configuration)
    {
        var raw = configuration?.GetConnectionString("qdrant");
        if (!string.IsNullOrWhiteSpace(raw))
        {
            foreach (var part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (part.StartsWith("Key=", StringComparison.OrdinalIgnoreCase))
                {
                    return part["Key=".Length..].Trim();
                }
            }
        }
        return configuration?["Qdrant:ApiKey"] ?? Environment.GetEnvironmentVariable("QDRANT_API_KEY");
    }
}
