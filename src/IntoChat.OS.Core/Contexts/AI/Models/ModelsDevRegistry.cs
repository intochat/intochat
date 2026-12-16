using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Models;

/// <summary>
/// Zero-key, free, 24h disk-cached loader for the open-source https://models.dev/api.json registry.
/// Hydrates <see cref="ModelCard"/> capabilities and token pricing automatically so IntoChat OS
/// doesn't have to hand-maintain model lists or price tables for cloud providers.
/// </summary>
public sealed class ModelsDevRegistry
{
    public const string DefaultEndpoint = "https://models.dev/api.json";
    private static readonly TimeSpan DefaultTtl = TimeSpan.FromHours(24);

    private readonly string _cachePath;
    private readonly string _endpoint;
    private readonly HttpClient _http;
    private readonly ILogger<ModelsDevRegistry> _logger;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    private readonly ConcurrentDictionary<string, ModelCard> _byModelId = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset _loadedAt = DateTimeOffset.MinValue;

    public ModelsDevRegistry(
        HttpClient? httpClient = null,
        string? cachePath = null,
        string? endpoint = null,
        ILogger<ModelsDevRegistry>? logger = null)
    {
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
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

    /// <summary>
    /// Refreshes the local disk cache from https://models.dev/api.json if older than 24 hours (or forced).
    /// Fails gracefully when offline, preserving any previously cached snapshot.
    /// </summary>
    public async Task<int> RefreshAsync(bool force = false, CancellationToken cancellationToken = default)
    {
        if (!force && _byModelId.Count > 0 && DateTimeOffset.UtcNow - _loadedAt < DefaultTtl)
        {
            return _byModelId.Count;
        }

        await _refreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!force && _byModelId.Count > 0 && DateTimeOffset.UtcNow - _loadedAt < DefaultTtl)
            {
                return _byModelId.Count;
            }

            var json = await _http.GetStringAsync(_endpoint, cancellationToken).ConfigureAwait(false);
            var parsed = ParseModelsDevJson(json);
            if (parsed.Count > 0)
            {
                _byModelId.Clear();
                foreach (var kvp in parsed)
                {
                    _byModelId[kvp.Key] = kvp.Value;
                }
                _loadedAt = DateTimeOffset.UtcNow;
                TryWriteToDisk(json);
            }
            return _byModelId.Count;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "models.dev refresh skipped (offline or unreachable); using cached catalog ({Count} models).", _byModelId.Count);
            return _byModelId.Count;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    public static Dictionary<string, ModelCard> ParseModelsDevJson(string json)
    {
        var result = new Dictionary<string, ModelCard>(StringComparer.OrdinalIgnoreCase);
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return result;
        }

        foreach (var providerProp in doc.RootElement.EnumerateObject())
        {
            var providerKey = providerProp.Name;
            if (!TryMapProvider(providerKey, out var provider))
            {
                continue;
            }

            if (providerProp.Value.ValueKind != JsonValueKind.Object ||
                !providerProp.Value.TryGetProperty("models", out var modelsEl) ||
                modelsEl.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            foreach (var modelProp in modelsEl.EnumerateObject())
            {
                var m = modelProp.Value;
                if (m.ValueKind != JsonValueKind.Object) { continue; }

                var id = m.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String
                    ? idEl.GetString() ?? modelProp.Name
                    : modelProp.Name;
                if (string.IsNullOrWhiteSpace(id)) { continue; }

                var name = m.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String
                    ? nameEl.GetString() ?? id
                    : id;

                var abilities = Abilities.Text;
                if (m.TryGetProperty("tool_call", out var tc) && tc.ValueKind == JsonValueKind.True) { abilities |= Abilities.Tools; }
                if (m.TryGetProperty("reasoning", out var rs) && rs.ValueKind == JsonValueKind.True) { abilities |= Abilities.Reasoning; }
                if (m.TryGetProperty("structured_output", out var so) && so.ValueKind == JsonValueKind.True) { abilities |= Abilities.StructuredOutput; }

                if (m.TryGetProperty("modalities", out var modEl) && modEl.ValueKind == JsonValueKind.Object)
                {
                    if (modEl.TryGetProperty("input", out var inEl) && inEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in inEl.EnumerateArray())
                        {
                            var s = item.GetString();
                            if (string.Equals(s, "image", StringComparison.OrdinalIgnoreCase)) { abilities |= Abilities.Vision; }
                            if (string.Equals(s, "audio", StringComparison.OrdinalIgnoreCase)) { abilities |= Abilities.Hear; }
                        }
                    }
                    if (modEl.TryGetProperty("output", out var outEl) && outEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in outEl.EnumerateArray())
                        {
                            var s = item.GetString();
                            if (string.Equals(s, "audio", StringComparison.OrdinalIgnoreCase)) { abilities |= Abilities.Speak; }
                            if (string.Equals(s, "image", StringComparison.OrdinalIgnoreCase)) { abilities |= Abilities.Image; }
                        }
                    }
                }

                ModelPrice? price = null;
                if (m.TryGetProperty("cost", out var costEl) && costEl.ValueKind == JsonValueKind.Object)
                {
                    var input = ReadDecimal(costEl, "input");
                    var output = ReadDecimal(costEl, "output");
                    var cached = ReadDecimal(costEl, "cache_read");
                    var reasoning = ReadDecimal(costEl, "reasoning");
                    if (input.HasValue || output.HasValue)
                    {
                        price = new ModelPrice(
                            InputPerMTok: input ?? 0m,
                            OutputPerMTok: output ?? 0m,
                            CachedInputPerMTok: cached,
                            ReasoningPerMTok: reasoning);
                    }
                }

                int? contextTokens = null;
                if (m.TryGetProperty("limit", out var limEl) &&
                    limEl.ValueKind == JsonValueKind.Object &&
                    limEl.TryGetProperty("context", out var ctxEl) &&
                    ctxEl.TryGetInt32(out var ctxVal))
                {
                    contextTokens = ctxVal;
                }

                var tier = (abilities & Abilities.Reasoning) != 0
                    ? Tier.Deep
                    : (price is { InputPerMTok: > 0m and <= 0.50m } ? Tier.Fast : Tier.Balanced);

                var card = new ModelCard(
                    Id: new ModelId(id),
                    Provider: provider,
                    Family: providerKey,
                    Name: name,
                    Where: Where.Cloud,
                    Can: abilities,
                    Tier: tier,
                    Price: price,
                    ContextWindowTokens: contextTokens);

                result[id] = card;
            }
        }

        return result;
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
        catch (Exception ex)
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
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not persist models.dev snapshot to {CachePath}.", _cachePath);
        }
    }

    private static decimal? ReadDecimal(JsonElement obj, string prop)
    {
        if (obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetDecimal(out var val))
        {
            return val;
        }
        return null;
    }

    private static bool TryMapProvider(string key, out AiProvider provider)
    {
        switch (key.ToLowerInvariant())
        {
            case "openai":
                provider = AiProvider.OpenAI;
                return true;
            case "anthropic":
                provider = AiProvider.Anthropic;
                return true;
            case "google":
            case "google-vertex":
                provider = AiProvider.Google;
                return true;
            case "openrouter":
                provider = AiProvider.OpenRouter;
                return true;
            case "azure":
            case "azure-cognitive-services":
                provider = AiProvider.AzureFoundry;
                return true;
            default:
                provider = default;
                return false;
        }
    }
}
