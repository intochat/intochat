using System.Text.Json;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Software.Assistant.Contracts;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.Assistant.Internal.Providers;

internal sealed record IntoChatClusterSnapshot(
    bool IsReachable,
    Uri? Endpoint,
    string[] DiscoveredModelIds,
    string? ClusterSummary,
    ModelModeDescriptorDto[] Modes,
    DateTimeOffset CapturedUtc,
    ClusterState State,
    IReadOnlyDictionary<string, string[]>? ModelCapabilities = null,
    Uri? VoiceWsUrl = null);

internal sealed class IntoChatClusterDiscovery(
    IntoChatInferenceHttpClient intoChatHttp,
    TimeProvider clock,
    SovereignHome home,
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
        var endpoint = runtimeEndpoint ?? options?.Value.IntoChatEndpoint ?? SparkClusterStore.TryResolveStoredEndpoint(home.RootPath);
        if (endpoint is null)
        {
            var lan = await SparkClusterStore.DiscoverLanAsync(home.RootPath, ct: ct).ConfigureAwait(false);
            if (lan is not null)
            {
                endpoint = lan.GatewayEndpoint;
                SparkClusterStore.Save(home.RootPath, endpoint, lan.VoiceWsEndpoint, clock);
            }
        }

        if (endpoint is null
            || string.Equals(endpoint.Host, "generativelanguage.googleapis.com", StringComparison.OrdinalIgnoreCase))
        {
            return new IntoChatClusterSnapshot(
                IsReachable: false,
                Endpoint: endpoint,
                DiscoveredModelIds: [],
                ClusterSummary: null,
                Modes: [],
                CapturedUtc: clock.GetUtcNow(),
                State: ClusterState.NotSetUp);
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

            var snapshot = await ProbeAsync(
                endpoint,
                persistDiscovered: runtimeEndpoint is null && options?.Value.IntoChatEndpoint is null,
                ct).ConfigureAwait(false);
            _cached = snapshot;
            return snapshot;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<IntoChatClusterSnapshot> ProbeAsync(Uri endpoint, bool persistDiscovered, CancellationToken ct)
    {
        var v1Base = EnsureV1Base(endpoint);
        var rootBase = StripV1Suffix(v1Base);

        var discoveredIds = new List<string>();
        var capabilities = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var reachable = false;
        var state = ClusterState.CannotAnswer;
        string? clusterSummary = null;
        Uri? voiceWsUrl = null;

        try
        {
            using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            probeCts.CancelAfter(TimeSpan.FromSeconds(3));
            using var modelsResp = await intoChatHttp.Http.GetAsync(new Uri(v1Base, "models"), probeCts.Token).ConfigureAwait(false);
            if (modelsResp.IsSuccessStatusCode)
            {
                reachable = true;
                var json = await modelsResp.Content.ReadAsStringAsync(probeCts.Token).ConfigureAwait(false);
                voiceWsUrl = ParseModels(json, discoveredIds, capabilities);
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
            // A server that lists models and has no health page is a plain model server.
            state = ClusterState.Ready;
            try
            {
                using var healthCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                healthCts.CancelAfter(TimeSpan.FromSeconds(2));
                using var healthResp = await intoChatHttp.Http.GetAsync(new Uri(rootBase, "cluster/health"), healthCts.Token).ConfigureAwait(false);
                if (healthResp.IsSuccessStatusCode)
                {
                    var healthJson = await healthResp.Content.ReadAsStringAsync(healthCts.Token).ConfigureAwait(false);
                    (clusterSummary, var healthVoiceWs, state) = ParseClusterHealth(healthJson);
                    voiceWsUrl ??= healthVoiceWs;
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

            if (voiceWsUrl is not null || discoveredIds.Any(static id => id.Contains("personaplex", StringComparison.OrdinalIgnoreCase)))
            {
                voiceWsUrl ??= SparkClusterStore.DeriveVoiceWsUri(endpoint);
            }

            if (persistDiscovered)
            {
                SparkClusterStore.Save(home.RootPath, endpoint, voiceWsUrl, clock);
            }
            else if (voiceWsUrl is not null && !SparkClusterStore.IsIsolatedTestEnvironment(home.RootPath))
            {
                var existing = SparkClusterStore.TryRead(home.RootPath);
                if (existing is null || !string.Equals(existing.Endpoint, endpoint.ToString().TrimEnd('/'), StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(existing.VoiceWsUrl, voiceWsUrl.ToString(), StringComparison.OrdinalIgnoreCase))
                {
                    SparkClusterStore.Save(home.RootPath, endpoint, voiceWsUrl, clock);
                }
            }
        }

        clusterSummary ??= reachable
            ? $"IntoChat Spark ({endpoint.Host}:{endpoint.Port}) · {discoveredIds.Count} model(s)"
            : null;

        var modes = BuildModes(reachable, discoveredIds, capabilities, voiceWsUrl);
        return new IntoChatClusterSnapshot(
            reachable,
            endpoint,
            [.. discoveredIds],
            clusterSummary,
            modes,
            clock.GetUtcNow(),
            state,
            capabilities,
            voiceWsUrl);
    }

    private ModelModeDescriptorDto[] BuildModes(
        bool reachable,
        IReadOnlyList<string> discoveredIds,
        IReadOnlyDictionary<string, string[]> capabilities,
        Uri? voiceWsUrl)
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
        var voiceModel = discoveredIds.FirstOrDefault(id =>
            HasDeclaredCapability(capabilities, id, "voice_to_voice")
            || string.Equals(id, "nvidia/personaplex-7b-v1", StringComparison.OrdinalIgnoreCase));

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

        if (voiceModel is not null || voiceWsUrl is not null)
        {
            modes.Add(new(
                "voice.talk",
                "PersonaPlex 7B Voice",
                AiModality.VoiceToVoice,
                voiceModel ?? "nvidia/personaplex-7b-v1",
                "PGX Spark (pgx-2)",
                IsReady: true,
                Summary: "Full-duplex low-latency voice-to-voice conversation over WebSocket."));
        }

        return [.. modes];
    }

    private static bool HasDeclaredCapability(
        IReadOnlyDictionary<string, string[]> capabilities,
        string modelId,
        string capability)
        => capabilities.TryGetValue(modelId, out var list)
        && list.Contains(capability, StringComparer.OrdinalIgnoreCase);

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

    private static Uri? ParseModels(string json, List<string> target, Dictionary<string, string[]> capabilities)
    {
        Uri? voiceWsUrl = null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("voice_ws_url", out var rootWs) && rootWs.ValueKind == JsonValueKind.String
                && Uri.TryCreate(rootWs.GetString(), UriKind.Absolute, out var parsedRootWs))
            {
                voiceWsUrl = parsedRootWs;
            }

            if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            {
                return voiceWsUrl;
            }

            foreach (var item in data.EnumerateArray())
            {
                if (!item.TryGetProperty("id", out var idProp))
                {
                    continue;
                }

                var id = idProp.GetString()?.Trim();
                if (string.IsNullOrWhiteSpace(id))
                {
                    continue;
                }

                target.Add(id);
                if (item.TryGetProperty("capabilities", out var capsProp) && capsProp.ValueKind == JsonValueKind.Array)
                {
                    var caps = new List<string>();
                    foreach (var cap in capsProp.EnumerateArray())
                    {
                        if (cap.ValueKind == JsonValueKind.String)
                        {
                            var val = cap.GetString()?.Trim();
                            if (!string.IsNullOrWhiteSpace(val)) { caps.Add(val); }
                        }
                    }

                    if (caps.Count > 0)
                    {
                        capabilities[id] = [.. caps];
                    }
                }

                if (voiceWsUrl is null
                    && item.TryGetProperty("voice_ws_url", out var itemWs)
                    && itemWs.ValueKind == JsonValueKind.String
                    && Uri.TryCreate(itemWs.GetString(), UriKind.Absolute, out var parsedItemWs))
                {
                    voiceWsUrl = parsedItemWs;
                }
            }
        }
        catch (JsonException)
        {
        }

        return voiceWsUrl;
    }

    private static (string? Summary, Uri? VoiceWsUrl, ClusterState State) ParseClusterHealth(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var summary = root.TryGetProperty("summary", out var summaryProp) && summaryProp.ValueKind == JsonValueKind.String
                ? summaryProp.GetString()
                : null;
            Uri? voiceWs = null;
            if (root.TryGetProperty("voice_ws_url", out var wsProp) && wsProp.ValueKind == JsonValueKind.String)
            {
                Uri.TryCreate(wsProp.GetString(), UriKind.Absolute, out voiceWs);
            }

            return (summary, voiceWs, ParseChatState(root));
        }
        catch (JsonException)
        {
        }

        return (null, null, ClusterState.Ready);
    }

    /// <summary>An older gateway has no states. It only says whether the chat engine answers.</summary>
    private static ClusterState ParseChatState(JsonElement health)
    {
        const string ChatEngine = "deepseek-v4-flash";
        if (health.TryGetProperty("states", out var states) && states.ValueKind == JsonValueKind.Object
            && states.TryGetProperty(ChatEngine, out var state) && state.ValueKind == JsonValueKind.String)
        {
            return state.GetString() switch
            {
                "loaded" => ClusterState.Ready,
                "starting" => ClusterState.Starting,
                _ => ClusterState.CannotAnswer,
            };
        }

        return health.TryGetProperty("backends", out var backends) && backends.ValueKind == JsonValueKind.Object
            && backends.TryGetProperty(ChatEngine, out var answers) && answers.ValueKind == JsonValueKind.False
                ? ClusterState.CannotAnswer
                : ClusterState.Ready;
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
