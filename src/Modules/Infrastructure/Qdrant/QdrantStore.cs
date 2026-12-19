using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Numerics.Tensors;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Infrastructure.Qdrant;

internal static class QdrantTelemetry
{
    public const string SourceName = "IntoChat.Qdrant";
    public static readonly ActivitySource Source = new(SourceName);
}

internal sealed partial class QdrantStore : IQdrant
{
    public const string HttpClientName = "IntoChat.Qdrant";

    private readonly string? _endpoint;
    private readonly string? _apiKey;
    private readonly HttpClient? _httpClient;
    private readonly IHttpClientFactory? _httpClientFactory;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, QdrantPoint>> _inMemory = new(StringComparer.Ordinal);

    public QdrantStore(
        ILogger<QdrantStore> logger,
        IConfiguration? configuration = null,
        HttpClient? httpClient = null,
        IHttpClientFactory? httpClientFactory = null)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _endpoint = ResolveEndpoint(configuration)?.TrimEnd('/');
        _apiKey = ResolveApiKey(configuration);
        _httpClient = httpClient;
        _httpClientFactory = httpClientFactory;
        if (_endpoint is null && httpClient?.BaseAddress is not null)
        {
            _endpoint = httpClient.BaseAddress.ToString().TrimEnd('/');
        }
        if (IsRemoteConfigured && _httpClient is null && _httpClientFactory is null)
        {
            throw new InvalidOperationException("QdrantStore requires HttpClient or IHttpClientFactory when remote Qdrant endpoint is configured.");
        }
    }

    public bool IsRemoteConfigured => !string.IsNullOrWhiteSpace(_endpoint) || _httpClient is not null;

    private HttpClient Client => _httpClient ?? _httpClientFactory!.CreateClient(HttpClientName);

    public async Task EnsureCollectionAsync(string collection, int vectorSize, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);
        if (!IsRemoteConfigured)
        {
            _inMemory.GetOrAdd(collection, static _ => new ConcurrentDictionary<Guid, QdrantPoint>());
            return;
        }
        await QdrantStoreRequests.EnsureCollectionAsync(Client, _endpoint!, _apiKey, _logger, collection, vectorSize, ct).ConfigureAwait(false);
    }

    internal async Task<(bool Reachable, string Detail)> ProbeHealthAsync(CancellationToken ct = default)
    {
        if (!IsRemoteConfigured) { return (true, "Qdrant remote endpoint is not configured (using in-process memory index)."); }
        try
        {
            using var req = QdrantStoreRequests.CreateRequest(HttpMethod.Get, QdrantStoreRequests.BuildUrl(_endpoint, "/collections"), _apiKey);
            using var resp = await Client.SendAsync(req, ct).ConfigureAwait(false);
            if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return (false, $"Qdrant '{_endpoint}' rejected API key ({(int)resp.StatusCode}).");
            }
            return resp.IsSuccessStatusCode ? (true, $"Qdrant '{_endpoint}' reachable.") : (false, $"Qdrant '{_endpoint}' returned HTTP {(int)resp.StatusCode}.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            WarnQdrantUnreachable(_logger, _endpoint, ex.Message, ex);
            return (false, $"Qdrant '{_endpoint}' unreachable: {ex.Message}");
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
        if (!IsRemoteConfigured)
        {
            var bucket = _inMemory.GetOrAdd(collection, static _ => new ConcurrentDictionary<Guid, QdrantPoint>());
            foreach (var p in points) { bucket[p.Id] = p; }
            return;
        }
        await QdrantStoreRequests.UpsertAsync(Client, _endpoint, _apiKey, collection, points, ct).ConfigureAwait(false);
    }

    public async Task<QdrantHit[]> SearchAsync(
        string collection, float[] vector, QdrantFilter? filter = null, int limit = 10, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);
        var capped = Math.Clamp(limit, 1, 100);
        using var activity = QdrantTelemetry.Source.StartActivity("qdrant.search", ActivityKind.Client);
        activity?.SetTag("db.system", "qdrant");
        activity?.SetTag("db.collection.name", collection);
        activity?.SetTag("qdrant.limit", capped);
        if (!IsRemoteConfigured)
        {
            if (!_inMemory.TryGetValue(collection, out var bucket)) { return []; }
            return bucket.Values
                .Where(p => MatchesFilter(p, filter))
                .Select(p => new QdrantHit(p.Id, Cosine(vector, p.Vector), p.Payload))
                .OrderByDescending(static h => h.Score)
                .Take(capped)
                .ToArray();
        }
        return await QdrantStoreRequests.SearchAsync(Client, _endpoint, _apiKey, collection, vector, filter, capped, ct).ConfigureAwait(false);
    }

    public async Task<QdrantPoint[]> ScrollAsync(string collection, int limit = 256, CancellationToken ct = default, QdrantFilter? filter = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);
        var capped = Math.Clamp(limit, 1, 1024);
        if (!IsRemoteConfigured)
        {
            return _inMemory.TryGetValue(collection, out var bucket)
                ? bucket.Values.Where(p => MatchesFilter(p, filter)).Take(capped).ToArray() : [];
        }
        return await QdrantStoreRequests.ScrollAsync(Client, _endpoint, _apiKey, collection, filter, capped, ct).ConfigureAwait(false);
    }

    public async Task DeleteAsync(string collection, QdrantFilter filter, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);
        ArgumentNullException.ThrowIfNull(filter);
        if (!IsRemoteConfigured)
        {
            if (!_inMemory.TryGetValue(collection, out var bucket)) { return; }
            foreach (var kv in bucket) { if (MatchesFilter(kv.Value, filter)) { bucket.TryRemove(kv.Key, out _); } }
            return;
        }
        await QdrantStoreRequests.DeleteAsync(Client, _endpoint, _apiKey, collection, filter, ct).ConfigureAwait(false);
    }

    internal static bool MatchesFilter(QdrantPoint point, QdrantFilter? filter)
    {
        if (filter is null) { return true; }
        if (!string.IsNullOrWhiteSpace(filter.BrainId) && (!point.Payload.TryGetValue("brainId", out var b) || !string.Equals(b, filter.BrainId, StringComparison.Ordinal))) { return false; }
        if (!string.IsNullOrWhiteSpace(filter.MemoryId) && (!point.Payload.TryGetValue("memoryId", out var m) || !string.Equals(m, filter.MemoryId, StringComparison.Ordinal))) { return false; }
        if (!string.IsNullOrWhiteSpace(filter.Source) && (!point.Payload.TryGetValue("source", out var s) || !string.Equals(s, filter.Source, StringComparison.OrdinalIgnoreCase))) { return false; }
        return MatchesDateWindow(point.Payload, filter);
    }

    internal static bool MatchesDateWindow(IReadOnlyDictionary<string, string> payload, QdrantFilter? filter)
    {
        if (filter is null || (filter.From is null && filter.To is null)) { return true; }
        if (!payload.TryGetValue("occurredAt", out var raw) || !DateTimeOffset.TryParse(raw, out var ts)) { return false; }
        if (filter.From is not null && ts < filter.From.Value) { return false; }
        return filter.To is null || ts <= filter.To.Value;
    }

    private static float Cosine(float[] a, float[] b)
    {
        if (a.Length == 0 || a.Length != b.Length) { return 0f; }
        var score = TensorPrimitives.CosineSimilarity(a, b);
        return float.IsFinite(score) ? score : 0f;
    }

    internal static string? ResolveEndpoint(IConfiguration? configuration)
    {
        var raw = configuration?.GetConnectionString("qdrant") ?? configuration?["Qdrant:Endpoint"] ?? Environment.GetEnvironmentVariable("QDRANT_URL");
        if (string.IsNullOrWhiteSpace(raw)) { return null; }
        foreach (var part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.StartsWith("Endpoint=", StringComparison.OrdinalIgnoreCase)) { return part["Endpoint=".Length..].Trim(); }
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
                if (part.StartsWith("Key=", StringComparison.OrdinalIgnoreCase)) { return part["Key=".Length..].Trim(); }
            }
        }
        return configuration?["Qdrant:ApiKey"] ?? Environment.GetEnvironmentVariable("QDRANT_API_KEY");
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Qdrant '{Endpoint}' health check unreachable: {Message}")]
    private static partial void WarnQdrantUnreachable(ILogger logger, string? endpoint, string message, Exception exception);
}
