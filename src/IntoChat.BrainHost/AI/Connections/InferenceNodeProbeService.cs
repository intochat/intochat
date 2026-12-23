using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using IntoChat.Capabilities.Connections;
using IntoChat.Capabilities.Http;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.Devices;
using IntoChat.Modules.Devices.Runtimes.OpenAiCompat;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.AI.Connections;

internal static partial class InferenceNodeProbeService
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(8);

    internal static async Task<(ConnectionProbeOutcome Outcome, DiscoveredNodeModel[] Models, NodeCapabilities DetectedCapabilities, string Detail)> ProbeEndpointAsync(
        IEgress? egress,
        string connectionKey,
        string endpoint,
        string? bearerToken,
        NodeCapabilities baseCapabilities,
        ILogger logger,
        CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(ProbeTimeout);
        try
        {
            var modelsUri = new Uri(NormalizeOpenAiV1Url(endpoint).TrimEnd('/') + "/models", UriKind.Absolute);
            using var request = new HttpRequestMessage(HttpMethod.Get, modelsUri);
            if (!string.IsNullOrWhiteSpace(bearerToken))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
            }

            var http = (egress ?? Egress.PublicOnly).Client(InferenceConnectionNeuron.HttpClientName);
            using var response = await http.SendAsync(request, timeoutCts.Token).ConfigureAwait(true);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return (ConnectionProbeOutcome.Expired, [], baseCapabilities, $"Authentication rejected ({(int)response.StatusCode}).");
            }
            if (!response.IsSuccessStatusCode)
            {
                return (ConnectionProbeOutcome.Failing, [], baseCapabilities, $"GET /v1/models returned HTTP {(int)response.StatusCode}.");
            }

            var body = await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(true);
            var models = ParseDiscoveredModels(body, out var detected);
            var mergedCaps = (baseCapabilities == NodeCapabilities.None ? NodeCapabilities.Chat : baseCapabilities) | detected;
            var detail = models.Length == 1 ? "1 model discovered" : $"{models.Length} models discovered";
            return (ConnectionProbeOutcome.Connected, models, mergedCaps, detail);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            WarnProbingInferenceNode(logger, ex, connectionKey, endpoint);
            return (ConnectionProbeOutcome.Failing, [], baseCapabilities, ex.Message);
        }
    }

    internal static DiscoveredNodeModel[] ParseDiscoveredModels(string json, out NodeCapabilities detected)
    {
        detected = NodeCapabilities.None;
        if (string.IsNullOrWhiteSpace(json)) { return []; }

        ModelsResponse? parsed;
        try { parsed = JsonSerializer.Deserialize(json, OpenAiCompatJson.Default.ModelsResponse); }
        catch (JsonException) { return []; }
        if (parsed?.Data is not { Length: > 0 } entries) { return []; }

        var results = new List<DiscoveredNodeModel>(entries.Length);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry.Id) || !seen.Add(entry.Id.Trim())) { continue; }
            var rawId = entry.Id.Trim();
            var known = KnownModels.Find(rawId);
            var abilities = known?.Can ?? InferNodeModelAbilities(rawId);
            detected |= ToCapabilities(abilities);
            results.Add(new DiscoveredNodeModel(rawId, known?.Name ?? rawId, abilities, known?.Tier ?? InferTier(rawId), known?.ContextWindowTokens));
        }
        return [.. results];
    }

    private static NodeCapabilities ToCapabilities(Abilities abilities)
    {
        var caps = NodeCapabilities.None;
        if (abilities.HasFlag(Abilities.Text)) { caps |= NodeCapabilities.Chat; }
        if (abilities.HasFlag(Abilities.Embed)) { caps |= NodeCapabilities.Embeddings; }
        if (abilities.HasFlag(Abilities.Hear)) { caps |= NodeCapabilities.Stt; }
        if (abilities.HasFlag(Abilities.Speak)) { caps |= NodeCapabilities.Tts; }
        if (abilities.HasFlag(Abilities.Talk)) { caps |= NodeCapabilities.Realtime; }
        return caps;
    }

    internal static Abilities InferNodeModelAbilities(string modelId)
    {
        var lower = modelId.ToLowerInvariant();
        if (ContainsAny(lower, "embed", "bge-", "nv-embed", "nomic-embed")) { return Abilities.Embed; }
        if (ContainsAny(lower, "parakeet", "canary", "whisper", "transcribe", "asr")) { return Abilities.Hear; }
        if (ContainsAny(lower, "magpie", "fastpitch", "kokoro", "tts", "orpheus")) { return Abilities.Speak; }

        var chat = OpenAiCompatRuntime.InferAbilities(modelId);
        if (ContainsAny(lower, "deepseek-r1", "qwq", "nemotron", "thinking")) { chat |= Abilities.Reasoning; }
        if (ContainsAny(lower, "-vl", "vision", "pixtral")) { chat |= Abilities.Vision; }
        return chat;
    }

    private static Tier InferTier(string modelId)
    {
        var lower = modelId.ToLowerInvariant();
        if (ContainsAny(lower, "70b", "72b", "120b", "405b", "deepseek-r1", "nemotron-ultra")) { return Tier.Deep; }
        return ContainsAny(lower, "1b", "3b", "mini", "nano", "flash") ? Tier.Fast : Tier.Balanced;
    }

    private static bool ContainsAny(string value, params ReadOnlySpan<string> needles)
    {
        foreach (var n in needles)
        {
            if (value.Contains(n, StringComparison.Ordinal)) { return true; }
        }
        return false;
    }

    internal static string NormalizeBaseUrl(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)
            || !Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https")
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new ArgumentException("Inference server endpoint must be an absolute HTTP or HTTPS URL without credentials or query parameters.", nameof(raw));
        }
        return uri.AbsoluteUri.TrimEnd('/');
    }

    internal static string NormalizeOpenAiV1Url(string normalizedBaseUrl)
    {
        var trimmed = normalizedBaseUrl.TrimEnd('/');
        return trimmed.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) ? trimmed : trimmed + "/v1";
    }

    internal static (string Url, string Title, string? Token) ParseBearerPayload(string rawSecretValue, string fallbackUrl, string fallbackTitle)
    {
        if (string.IsNullOrWhiteSpace(rawSecretValue)) { return (fallbackUrl, fallbackTitle, null); }
        var trimmed = rawSecretValue.Trim();
        if (!trimmed.StartsWith('{')) { return (fallbackUrl, fallbackTitle, trimmed); }
        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            var root = doc.RootElement;
            var url = root.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() ?? fallbackUrl : fallbackUrl;
            var title = root.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? fallbackTitle : fallbackTitle;
            var token = root.TryGetProperty("token", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : null;
            return (url, title, string.IsNullOrWhiteSpace(token) ? null : token.Trim());
        }
        catch (JsonException) { return (fallbackUrl, fallbackTitle, trimmed); }
    }

    internal static bool IsPrivateOrLocalHost(string url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && (uri.IsLoopback
                || uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
                || uri.Host.EndsWith(".ts.net", StringComparison.OrdinalIgnoreCase)
                || uri.Host.StartsWith("10.", StringComparison.Ordinal)
                || uri.Host.StartsWith("192.168.", StringComparison.Ordinal)
                || uri.Host.StartsWith("100.", StringComparison.Ordinal));

    [LoggerMessage(Level = LogLevel.Warning, Message = "Probing inference node '{ConnectionKey}' at {Endpoint} failed.")]
    private static partial void WarnProbingInferenceNode(ILogger logger, Exception exception, string connectionKey, string endpoint);
}
