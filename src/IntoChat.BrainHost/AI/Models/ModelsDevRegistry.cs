using System.Collections.Concurrent;
using IntoChat.Capabilities.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.Modules.AI.Models;

public sealed class ModelsDevRegistry
{
    public const string DefaultEndpoint = "https://models.dev/api.json";
    public const string HttpClientName = "IntoChat.Modules.AI.ModelsDev";
    private static readonly TimeSpan DefaultTtl = TimeSpan.FromHours(24);
    private static readonly IEgress FallbackEgress = Egress.Standalone(EgressPolicy.Public, EgressHost.Hosted);

    private readonly string _cachePath;
    private readonly string _endpoint;
    private readonly IHttpClientFactory? _httpClientFactory;
    private readonly HttpClient? _httpClient;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ModelsDevRegistry> _logger;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    private readonly ConcurrentDictionary<string, ModelCard> _byModelId = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset _loadedAt = DateTimeOffset.MinValue;

    [ActivatorUtilitiesConstructor]
    public ModelsDevRegistry(
        IHttpClientFactory? httpClientFactory = null,
        TimeProvider? timeProvider = null,
        ILogger<ModelsDevRegistry>? logger = null)
        : this(httpClient: null, cachePath: null, endpoint: null, logger: logger, httpClientFactory: httpClientFactory, timeProvider: timeProvider)
    {
    }

    public ModelsDevRegistry(
        HttpClient? httpClient = null,
        string? cachePath = null,
        string? endpoint = null,
        ILogger<ModelsDevRegistry>? logger = null,
        IHttpClientFactory? httpClientFactory = null,
        TimeProvider? timeProvider = null)
    {
        _httpClient = httpClient;
        _httpClientFactory = httpClientFactory;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _endpoint = string.IsNullOrWhiteSpace(endpoint) ? DefaultEndpoint : endpoint;
        _cachePath = cachePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "intochat",
            "cache",
            "models-dev.json");
        _logger = logger ?? NullLogger<ModelsDevRegistry>.Instance;

        TryLoadFromDisk();
    }

    public IReadOnlyCollection<ModelCard> All => _byModelId.Values.ToArray();

    public bool TryGet(string modelId, out ModelCard card)
    {
        if (string.IsNullOrWhiteSpace(modelId))
        {
            card = null!;
            return false;
        }

        return _byModelId.TryGetValue(modelId, out card!);
    }

    public bool TryGetPrice(string modelId, out ModelPrice price)
    {
        if (TryGet(modelId, out var card) && card.Price is { } p)
        {
            price = p;
            return true;
        }

        price = null!;
        return false;
    }

    public async Task<int> RefreshAsync(bool force = false, CancellationToken cancellationToken = default)
    {
        if (!force && _byModelId.Count > 0 && _timeProvider.GetUtcNow() - _loadedAt < DefaultTtl) { return _byModelId.Count; }

        await _refreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!force && _byModelId.Count > 0 && _timeProvider.GetUtcNow() - _loadedAt < DefaultTtl) { return _byModelId.Count; }
            return await FetchAndStoreAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "models.dev refresh skipped (offline or unreachable); using cached catalog ({Count} models).", _byModelId.Count);
            return _byModelId.Count;
        }
        finally { _refreshLock.Release(); }
    }

    private async Task<int> FetchAndStoreAsync(CancellationToken cancellationToken)
    {
        using var client = ResolveHttpClient(out var ownsClient);
        var json = await client.GetStringAsync(_endpoint, cancellationToken).ConfigureAwait(false);
        var parsed = ParseModelsDevJson(json);
        if (parsed.Count > 0)
        {
            _byModelId.Clear();
            foreach (var kvp in parsed) { _byModelId[kvp.Key] = kvp.Value; }
            _loadedAt = _timeProvider.GetUtcNow();
            TryWriteToDisk(json);
        }

        if (!ownsClient) { GC.SuppressFinalize(client); }
        return _byModelId.Count;
    }

    public static Dictionary<string, ModelCard> ParseModelsDevJson(string json)
        => ModelsDevJsonParser.Parse(json);

    private HttpClient ResolveHttpClient(out bool ownsClient)
    {
        if (_httpClient is not null)
        {
            ownsClient = false;
            return _httpClient;
        }

        ownsClient = true;
        var client = _httpClientFactory is not null
            ? _httpClientFactory.CreateClient(HttpClientName)
            : FallbackEgress.Client(HttpClientName);
        client.Timeout = TimeSpan.FromSeconds(15);
        return client;
    }

    private void TryLoadFromDisk()
    {
        try
        {
            if (!File.Exists(_cachePath)) { return; }
            var json = File.ReadAllText(_cachePath);
            var parsed = ParseModelsDevJson(json);
            foreach (var kvp in parsed)
            {
                _byModelId[kvp.Key] = kvp.Value;
            }

            _loadedAt = File.GetLastWriteTimeUtc(_cachePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogDebug(ex, "Could not load cached models.dev snapshot from {CachePath}.", _cachePath);
        }
    }

    private void TryWriteToDisk(string json)
    {
        try
        {
            var dir = Path.GetDirectoryName(_cachePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(_cachePath, json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _logger.LogDebug(ex, "Could not persist models.dev snapshot to {CachePath}.", _cachePath);
        }
    }
}
