using System.Text.Json;
using IntoChat.Sdk.AI;
using IntoChat.Software.Assistant.Contracts;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.Assistant.Internal.Providers;

internal sealed record IntoChatClusterSnapshot(
    bool IsReachable,
    Uri? Endpoint,
    string[] DiscoveredModelIds,
    string? ClusterSummary,
    ModelModeDescriptorDto[] Modes,
    DateTimeOffset CapturedUtc);

internal sealed class IntoChatClusterDiscovery(
    IntoChatInferenceHttpClient intoChatHttp,
    TimeProvider clock,
    IOptions<AssistantOptions>? options = null)
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(15);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IntoChatClusterSnapshot? _cached;

    public void Invalidate() => _cached = null;

    public async Task<IntoChatClusterSnapshot> DiscoverAsync(
        Uri? runtimeEndpoint = null,
        bool forceRefresh = false,
        CancellationToken ct = default)
    {
        var endpoint = runtimeEndpoint ?? options?.Value.IntoChatEndpoint;
        if (endpoint is null
            || string.Equals(endpoint.Host, "generativelanguage.googleapis.com", StringComparison.OrdinalIgnoreCase))
        {
            return new IntoChatClusterSnapshot(
                IsReachable: false,
                Endpoint: endpoint,
                DiscoveredModelIds: [],
                ClusterSummary: null,
                Modes: [],
                CapturedUtc: clock.GetUtcNow());
        }

        var now = clock.GetUtcNow();
        if (!forceRefresh
            && _cached is { } hit
            && hit.Endpoint == endpoint
            && now - hit.CapturedUtc < CacheTtl)
        {
            return hit;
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
                return hit2;
            }

            var snapshot = await ProbeAsync(endpoint, ct).ConfigureAwait(false);
            _cached = snapshot;
            return snapshot;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<IntoChatClusterSnapshot> ProbeAsync(Uri endpoint, CancellationToken ct)
    {
        var v1Base = EnsureV1Base(endpoint);
        var rootBase = StripV1Suffix(v1Base);

        var discoveredIds = new List<string>();
        var reachable = false;
        string? clusterSummary = null;

        try
        {
            using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            probeCts.CancelAfter(TimeSpan.FromSeconds(3));
            using var modelsResp = await intoChatHttp.Http.GetAsync(new Uri(v1Base, "models"), probeCts.Token).ConfigureAwait(false);
            if (modelsResp.IsSuccessStatusCode)
            {
                reachable = true;
                var json = await modelsResp.Content.ReadAsStringAsync(probeCts.Token).ConfigureAwait(false);
                ParseModels(json, discoveredIds);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
        }
        catch (HttpRequestException)
        {
        }
        catch (JsonException)
        {
        }

        if (reachable)
        {
            try
            {
                using var healthCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                healthCts.CancelAfter(TimeSpan.FromSeconds(2));
                using var healthResp = await intoChatHttp.Http.GetAsync(new Uri(rootBase, "cluster/health"), healthCts.Token).ConfigureAwait(false);
                if (healthResp.IsSuccessStatusCode)
                {
                    var healthJson = await healthResp.Content.ReadAsStringAsync(healthCts.Token).ConfigureAwait(false);
                    clusterSummary = ParseClusterSummary(healthJson);
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
            }
            catch (HttpRequestException)
            {
            }
            catch (JsonException)
            {
            }
        }

        clusterSummary ??= reachable
            ? $"IntoChat Spark ({endpoint.Host}:{endpoint.Port}) · {discoveredIds.Count} model(s)"
            : null;

        var modes = BuildModes(reachable, discoveredIds);
        return new IntoChatClusterSnapshot(
            reachable,
            endpoint,
            [.. discoveredIds],
            clusterSummary,
            modes,
            clock.GetUtcNow());
    }

    private ModelModeDescriptorDto[] BuildModes(bool reachable, IReadOnlyList<string> discoveredIds)
    {
        if (!reachable)
        {
            return [];
        }

        var modes = new List<ModelModeDescriptorDto>();
        var deepModel = ResolveBestMatch(discoveredIds, options?.Value.IntoChatDeepModel, "deepseek-v4-flash", "intochat/deep");
        var fastModel = ResolveBestMatch(discoveredIds, options?.Value.IntoChatMediumModel, "deepseek-v4-flash", "muse-glimmer-1.5-uncensored", "intochat/fast");
        var uncensoredModel = ResolveBestMatch(discoveredIds, options?.Value.IntoChatUncensoredModel, "muse-glimmer-1.5-uncensored", "intochat/uncensored");
        var visionModel = ResolveBestMatch(discoveredIds, options?.Value.IntoChatVisionModel, "muse-glimmer-1.5-uncensored", "intochat/vision");
        var imageModel = ResolveBestMatch(discoveredIds, options?.Value.IntoChatImageModel, "flux-schnell");

        modes.Add(new(
            "intochat/auto",
            "IntoChat Auto",
            AiModality.Chat,
            fastModel ?? deepModel ?? "deepseek-v4-flash",
            "IntoChat Spark Cluster",
            IsReady: true,
            Summary: "Smart auto router prioritizing private PGX cluster (DeepSeek V4 Flash + Muse Glimmer 1.5)."));

        if (deepModel is not null)
        {
            modes.Add(new(
                "intochat/deep",
                "DeepSeek V4 Flash (284B TP=2)",
                AiModality.Chat,
                deepModel,
                "PGX Cluster (2x GB10)",
                IsReady: true,
                Summary: "Tensor-parallel 284B MoE reasoning & coding across paired ThinkStation PGX nodes."));
        }

        if (uncensoredModel is not null)
        {
            modes.Add(new(
                "intochat/uncensored",
                "Muse Glimmer 1.5 Uncensored (1M)",
                AiModality.Chat,
                uncensoredModel,
                "PGX Spark (pgx-1)",
                IsReady: true,
                IsUncensored: true,
                Summary: "Uncensored 1M-context chat, tools & multimodal model."));
        }

        if (visionModel is not null)
        {
            modes.Add(new(
                "intochat/vision",
                "Muse Glimmer 1.5 Vision",
                AiModality.Chat,
                visionModel,
                "PGX Spark (pgx-1)",
                IsReady: true,
                IsUncensored: true,
                Summary: "High-resolution multimodal image understanding."));
        }

        if (imageModel is not null && discoveredIds.Contains(imageModel, StringComparer.OrdinalIgnoreCase))
        {
            modes.Add(new(
                "image.flux",
                "FLUX.1-schnell Image Gen",
                AiModality.ImageGen,
                imageModel,
                "PGX Spark (pgx-2 on-demand)",
                IsReady: true,
                Summary: "On-demand FLUX.1-schnell image generation (0 GiB idle)."));
        }

        return [.. modes];
    }

    private static string? ResolveBestMatch(IReadOnlyList<string> discovered, params string?[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            var match = discovered.FirstOrDefault(id => string.Equals(id, candidate, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }

        return candidates.FirstOrDefault(static c => !string.IsNullOrWhiteSpace(c));
    }

    private static void ParseModels(string json, List<string> target)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            foreach (var item in data.EnumerateArray())
            {
                if (item.TryGetProperty("id", out var idProp))
                {
                    var id = idProp.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        target.Add(id);
                    }
                }
            }
        }
        catch (JsonException)
        {
        }
    }

    private static string? ParseClusterSummary(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("summary", out var summaryProp) && summaryProp.ValueKind == JsonValueKind.String)
            {
                return summaryProp.GetString();
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }

    internal static Uri EnsureV1Base(Uri endpoint)
    {
        var raw = endpoint.AbsoluteUri.TrimEnd('/');
        if (raw.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
            || raw.EndsWith("/openai", StringComparison.OrdinalIgnoreCase))
        {
            return new Uri(raw + "/");
        }

        return new Uri(raw + "/v1/");
    }

    internal static Uri StripV1Suffix(Uri v1Base)
    {
        var raw = v1Base.AbsoluteUri.TrimEnd('/');
        if (raw.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
        {
            raw = raw[..^3].TrimEnd('/');
        }

        return new Uri(raw + "/");
    }
}
