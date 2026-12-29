using System.Text.Json;
using IntoChat.Sdk.AI;
using IntoChat.Software.Assistant.Contracts;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.Assistant.Internal.Providers;

internal sealed class OpenAiCompatibleHttpClient(HttpClient http)
{
    public HttpClient Http { get; } = http;
}

internal sealed class OpenAiModelDiscovery(
    OpenAiHttpClient openAi,
    OpenAiCompatibleHttpClient openAiCompatible,
    TimeProvider clock,
    IOptions<AssistantOptions>? options = null)
{
    private static readonly Uri DefaultOpenAiUri = new("https://api.openai.com/v1/");
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromMilliseconds(2500);

    internal static readonly ModelDescriptorDto[] CuratedModels =
    [
        new("gpt-5", "GPT-5", "Flagship reasoning, coding & tools") { Tags = ["OpenAI", "Reasoning"] },
        new("gpt-5-mini", "GPT-5 Mini", "Fast, capable everyday cloud model") { Tags = ["OpenAI", "Fast"] },
        new("gpt-4.1", "GPT-4.1", "General reasoning & structured tool calling") { Tags = ["OpenAI"] },
        new("gpt-4.1-mini", "GPT-4.1 Mini", "Low-latency everyday replies") { Tags = ["OpenAI", "Fast"] },
    ];

    private static readonly string[] PreferredOrder =
    [
        "gpt-5",
        "gpt-5-mini",
        "gpt-4.1",
        "gpt-4.1-mini",
        "o4-mini",
        "o3",
        "gpt-4o",
        "gpt-4o-mini",
    ];

    private readonly SemaphoreSlim _gate = new(1, 1);
    private (Uri Endpoint, DateTimeOffset CapturedUtc, ModelDescriptorDto[] Models)? _cached;

    public async Task<ModelDescriptorDto[]> DiscoverModelsAsync(
        Uri? endpointOverride = null,
        bool forceRefresh = false,
        CancellationToken ct = default)
    {
        var endpoint = ResolveEndpoint(endpointOverride);
        var now = clock.GetUtcNow();
        if (!forceRefresh
            && _cached is { } hit
            && hit.Endpoint == endpoint
            && now - hit.CapturedUtc < CacheTtl)
        {
            return hit.Models;
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            now = clock.GetUtcNow();
            if (!forceRefresh
                && _cached is { } hit2
                && hit2.Endpoint == endpoint
                && now - hit2.CapturedUtc < CacheTtl)
            {
                return hit2.Models;
            }

            var live = await FetchModelsAsync(endpoint, ct).ConfigureAwait(false);
            var resolved = live.Length > 0 ? live : CuratedModels;
            _cached = (endpoint, clock.GetUtcNow(), resolved);
            return resolved;
        }
        finally
        {
            _gate.Release();
        }
    }

    private Uri ResolveEndpoint(Uri? endpointOverride)
        => endpointOverride ?? options?.Value.OpenAiEndpoint ?? openAi.Http.BaseAddress ?? DefaultOpenAiUri;

    private async Task<ModelDescriptorDto[]> FetchModelsAsync(Uri baseUri, CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(ProbeTimeout);
        try
        {
            var isCustom = !string.Equals(baseUri.Host, "api.openai.com", StringComparison.OrdinalIgnoreCase);
            var http = isCustom ? openAiCompatible.Http : openAi.Http;
            var modelsUri = new Uri(EnsureTrailingSlash(baseUri), "models");
            using var resp = await http.GetAsync(modelsUri, timeoutCts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return [];
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: timeoutCts.Token).ConfigureAwait(false);
            if (!doc.RootElement.TryGetProperty("data", out var dataEl) || dataEl.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in dataEl.EnumerateArray())
            {
                var id = item.TryGetProperty("id", out var idEl) ? idEl.GetString()?.Trim() : null;
                if (string.IsNullOrWhiteSpace(id) || !IsSupportedChatModel(id, isCustom))
                {
                    continue;
                }

                ids.Add(id);
            }

            if (ids.Count == 0)
            {
                return [];
            }

            var ordered = ids
                .OrderBy(static id =>
                {
                    var idx = Array.FindIndex(PreferredOrder, p => string.Equals(p, id, StringComparison.OrdinalIgnoreCase));
                    return idx >= 0 ? idx : 100;
                })
                .ThenBy(static id => id, StringComparer.OrdinalIgnoreCase)
                .Take(12)
                .Select(id => DescribeModel(id, isCustom))
                .ToArray();

            return ordered;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException or InvalidOperationException)
        {
            return [];
        }
    }

    private static bool IsSupportedChatModel(string id, bool isCustomEndpoint)
    {
        var lower = id.ToLowerInvariant();
        if (lower.Contains("embedding", StringComparison.Ordinal)
            || lower.Contains("whisper", StringComparison.Ordinal)
            || lower.Contains("tts", StringComparison.Ordinal)
            || lower.Contains("dall-e", StringComparison.Ordinal)
            || lower.Contains("moderation", StringComparison.Ordinal)
            || lower.Contains("transcribe", StringComparison.Ordinal)
            || lower.Contains("realtime", StringComparison.Ordinal)
            || lower.Contains("audio", StringComparison.Ordinal)
            || lower.Contains("image", StringComparison.Ordinal))
        {
            return false;
        }

        if (isCustomEndpoint)
        {
            return true;
        }

        return lower.StartsWith("gpt-5", StringComparison.Ordinal)
            || lower.StartsWith("gpt-4.1", StringComparison.Ordinal)
            || lower.StartsWith("gpt-4o", StringComparison.Ordinal)
            || lower.StartsWith("o3", StringComparison.Ordinal)
            || lower.StartsWith("o4", StringComparison.Ordinal);
    }

    private static ModelDescriptorDto DescribeModel(string id, bool isCustomEndpoint)
    {
        var curated = CuratedModels.FirstOrDefault(m => string.Equals(m.ModelId, id, StringComparison.OrdinalIgnoreCase));
        if (curated is not null)
        {
            return curated;
        }

        var tag = isCustomEndpoint ? "OpenAI-Compatible" : "OpenAI";
        var subtitle = isCustomEndpoint ? "Custom OpenAI-compatible endpoint" : "OpenAI Cloud";
        return new ModelDescriptorDto(id, id, subtitle, IsLocal: false) { Tags = [tag] };
    }

    private static Uri EnsureTrailingSlash(Uri uri)
        => uri.AbsoluteUri.EndsWith('/') ? uri : new Uri(uri.AbsoluteUri + "/");
}
