using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Runtimes.OpenAiCompat;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OpenAI;

namespace IntoChat.OS.Modules.AI.Connections;

[GenerateSerializer, Alias("ai.inference-connection-state")]
internal sealed partial record InferenceConnectionState : ConnectionState
{
    [Id(0)] public string Title { get; set; } = "";
    [Id(1)] public string Endpoint { get; set; } = "";
    [Id(2)] public InferenceNodeKind Kind { get; set; } = InferenceNodeKind.RemoteCluster;
    [Id(3)] public NodeCapabilities Capabilities { get; set; } = NodeCapabilities.Chat | NodeCapabilities.Embeddings;
    [Id(4)] public DiscoveredNodeModel[] DiscoveredModels { get; set; } = [];
    [Id(5)] public string? LastError { get; set; }
}

// Brain-scoped connection neuron ({brain}/connection/ai-node/{name}) for NVIDIA DGX Spark (vLLM / NIM / Riva / fine-tuning)
// and OpenAI-compatible local/LAN servers. Uses DigitalBrain's built-in ConnectionNeuron vault sealing so raw Bearer tokens
// never leave UseCredentialAsync.
[Neuron(IInferenceConnection.ConnectorId, State = "ai.inference-node")]
internal sealed partial class InferenceConnectionNeuron : ConnectionNeuron<InferenceConnectionState>, IInferenceConnection
{
    internal const string HttpClientName = "IntoChat.OS.Modules.AI.InferenceNode";
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(8);

    private readonly IEgress? _egress;
    private readonly ILogger _logger;

    public InferenceConnectionNeuron() : this(null, null) { }

    [ActivatorUtilitiesConstructor]
    public InferenceConnectionNeuron(
        IEgress? egress = null,
        ILogger<InferenceConnectionNeuron>? logger = null)
    {
        _egress = egress;
        _logger = (ILogger?)logger ?? NullLogger<InferenceConnectionNeuron>.Instance;
    }

    public Task<InferenceNodeView> ReadNode(CancellationToken ct = default)
        => Task.FromResult(ToView(Snapshot));

    public async Task<InferenceNodeView> ConfigureNode(InferenceNodeConfig config, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        var normalizedEndpoint = NormalizeBaseUrl(config.Endpoint);
        var title = string.IsNullOrWhiteSpace(config.Title) ? Key.Connection : config.Title.Trim();

        var pending = Snapshot with
        {
            Title = title,
            Endpoint = normalizedEndpoint,
            Kind = config.Kind,
            Capabilities = config.Capabilities == NodeCapabilities.None ? NodeCapabilities.Chat : config.Capabilities,
            AuthMethodId = string.IsNullOrWhiteSpace(Snapshot.AuthMethodId) ? "none" : Snapshot.AuthMethodId,
            LastError = null,
        };

        var probe = await ProbeEndpointAsync(normalizedEndpoint, bearerToken: await TryReadOptionalTokenAsync(ct).ConfigureAwait(true), pending.Capabilities, ct).ConfigureAwait(true);
        var now = (ServiceProvider.GetService<TimeProvider>() ?? Context.Time).GetUtcNow();

        if (probe.Outcome == ConnectionProbeOutcome.Connected)
        {
            var connected = pending with
            {
                Status = ConnectionStatus.Connected,
                DiscoveredModels = probe.Models,
                Capabilities = probe.DetectedCapabilities,
                LastProbedAt = now,
                Detail = probe.Detail,
                LastError = null,
            };
            await Record(connected, new ConnectionConnected(Key.Connector, Key.Connection, connected.AuthMethodId, title, now)).ConfigureAwait(true);
            await PublishAsync(new ConnectionDescribed(Key.Connector, Key.Connection, title, normalizedEndpoint, probe.Models.Length)).ConfigureAwait(true);
            await PublishAsync(new InferenceNodeChanged(ToView(connected))).ConfigureAwait(true);
            return ToView(connected);
        }

        var failing = pending with
        {
            Status = probe.Outcome == ConnectionProbeOutcome.Expired ? ConnectionStatus.Expired : ConnectionStatus.Failing,
            LastProbedAt = now,
            Detail = probe.Detail,
            LastError = probe.Detail,
        };
        await Record(failing, new ConnectionFailing(Key.Connector, Key.Connection, probe.Detail ?? "Probe failed.", now)).ConfigureAwait(true);
        await PublishAsync(new ConnectionDescribed(Key.Connector, Key.Connection, title, normalizedEndpoint, failing.DiscoveredModels.Length)).ConfigureAwait(true);
        await PublishAsync(new InferenceNodeChanged(ToView(failing))).ConfigureAwait(true);
        return ToView(failing);
    }

    protected override async Task OnConnectedAsync()
    {
        // When connected via IConnectionSecretBinder.BindBearerEndpointAsync, extract non-secret { url, title } inside UseCredentialAsync.
        var extracted = await UseCredentialAsync((credential, _) =>
        {
            var (url, title, _) = ParseBearerPayload(credential.Value, Snapshot.Endpoint, Snapshot.Title);
            return Task.FromResult((Url: url, Title: title));
        }, CancellationToken.None).ConfigureAwait(true);

        var endpoint = string.IsNullOrWhiteSpace(extracted.Url) ? Snapshot.Endpoint : NormalizeBaseUrl(extracted.Url);
        var title = string.IsNullOrWhiteSpace(extracted.Title)
            ? (string.IsNullOrWhiteSpace(Snapshot.Title) ? Key.Connection : Snapshot.Title)
            : extracted.Title;

        var updated = Snapshot with
        {
            Endpoint = endpoint,
            Title = title,
            Kind = Snapshot.Kind == InferenceNodeKind.CloudProvider && IsPrivateOrLocalHost(endpoint)
                ? InferenceNodeKind.RemoteCluster
                : Snapshot.Kind,
        };
        await SaveQuietly(updated).ConfigureAwait(true);
        await PublishAsync(new ConnectionDescribed(Key.Connector, Key.Connection, title, endpoint, updated.DiscoveredModels.Length)).ConfigureAwait(true);
    }

    protected override async Task<ConnectionProbeResult> ProbeAsync(Credential credential, CancellationToken ct)
    {
        var (url, title, token) = ParseBearerPayload(credential.Value, Snapshot.Endpoint, Snapshot.Title);
        var endpoint = NormalizeBaseUrl(string.IsNullOrWhiteSpace(url) ? Snapshot.Endpoint : url);
        var resolvedTitle = string.IsNullOrWhiteSpace(title) ? Key.Connection : title;

        var probe = await ProbeEndpointAsync(endpoint, token, Snapshot.Capabilities, ct).ConfigureAwait(true);
        if (probe.Outcome == ConnectionProbeOutcome.Connected)
        {
            var next = Snapshot with
            {
                Endpoint = endpoint,
                Title = resolvedTitle,
                DiscoveredModels = probe.Models,
                Capabilities = probe.DetectedCapabilities,
                LastError = null,
            };
            await SaveQuietly(next).ConfigureAwait(true);
            await PublishAsync(new ConnectionDescribed(Key.Connector, Key.Connection, resolvedTitle, endpoint, probe.Models.Length)).ConfigureAwait(true);
            await PublishAsync(new InferenceNodeChanged(ToView(next))).ConfigureAwait(true);
            return ConnectionProbeResult.Connected(probe.Detail);
        }

        return probe.Outcome == ConnectionProbeOutcome.Expired
            ? ConnectionProbeResult.Expired(probe.Detail ?? "Authentication expired.")
            : ConnectionProbeResult.Failing(probe.Detail ?? "Endpoint probe failed.");
    }

    public async Task<InferenceChatReply> CompleteChat(InferenceChatRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ModelId);
        EnsureReady();

        var token = await TryReadOptionalTokenAsync(ct).ConfigureAwait(true);
        var client = CreateOpenAiClient(Snapshot.Endpoint, token).GetChatClient(request.ModelId).AsIChatClient();
        var messages = MapMessages(request.Messages);
        var options = new ChatOptions
        {
            ModelId = request.ModelId,
            MaxOutputTokens = request.MaxOutputTokens,
            Temperature = request.Temperature,
        };
        if (request.Tools is { Length: > 0 })
        {
            options.Tools = [.. request.Tools.Select(BuildSchemaOnlyTool)];
        }

        var response = await client.GetResponseAsync(messages, options, ct).ConfigureAwait(true);
        var toolCalls = response.Messages
            .SelectMany(static m => m.Contents.OfType<FunctionCallContent>())
            .Select(static fc => new InferenceChatToolCall(
                fc.CallId,
                fc.Name,
                fc.Arguments is null ? "{}" : AiToolArgumentsJson.SerializeObjectMap(fc.Arguments)))
            .ToArray();

        return new InferenceChatReply(
            response.Text ?? string.Empty,
            toolCalls,
            response.Usage?.InputTokenCount,
            response.Usage?.OutputTokenCount);
    }

    public async IAsyncEnumerable<InferenceChatStreamUpdate> StreamChat(
        InferenceChatRequest request,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ModelId);
        EnsureReady();

        var token = await TryReadOptionalTokenAsync(ct).ConfigureAwait(true);
        var client = CreateOpenAiClient(Snapshot.Endpoint, token).GetChatClient(request.ModelId).AsIChatClient();
        var messages = MapMessages(request.Messages);
        var options = new ChatOptions
        {
            ModelId = request.ModelId,
            MaxOutputTokens = request.MaxOutputTokens,
            Temperature = request.Temperature,
        };
        if (request.Tools is { Length: > 0 })
        {
            options.Tools = [.. request.Tools.Select(BuildSchemaOnlyTool)];
        }

        await foreach (var update in client.GetStreamingResponseAsync(messages, options, ct).ConfigureAwait(true))
        {
            var calls = update.Contents
                .OfType<FunctionCallContent>()
                .Select(static fc => new InferenceChatToolCall(
                    fc.CallId,
                    fc.Name,
                    fc.Arguments is null ? "{}" : AiToolArgumentsJson.SerializeObjectMap(fc.Arguments)))
                .ToArray();
            var usage = update.Contents.OfType<UsageContent>().FirstOrDefault()?.Details;
            if (!string.IsNullOrEmpty(update.Text) || calls.Length > 0 || usage is not null)
            {
                yield return new InferenceChatStreamUpdate(
                    string.IsNullOrEmpty(update.Text) ? null : update.Text,
                    calls.Length > 0 ? calls : null,
                    usage?.InputTokenCount,
                    usage?.OutputTokenCount);
            }
        }
    }

    public async Task<float[][]> GenerateEmbeddings(string modelId, string[] inputs, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        ArgumentNullException.ThrowIfNull(inputs);
        EnsureReady();

        var token = await TryReadOptionalTokenAsync(ct).ConfigureAwait(true);
        var generator = CreateOpenAiClient(Snapshot.Endpoint, token).GetEmbeddingClient(modelId).AsIEmbeddingGenerator();
        var generated = await generator.GenerateAsync(inputs, cancellationToken: ct).ConfigureAwait(true);
        return [.. generated.Select(static e => e.Vector.ToArray())];
    }

    public async Task<string> TranscribeAudio(string modelId, byte[] wavBytes, string? language = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        ArgumentNullException.ThrowIfNull(wavBytes);
        EnsureReady();

        var token = await TryReadOptionalTokenAsync(ct).ConfigureAwait(true);
        var stt = CreateOpenAiClient(Snapshot.Endpoint, token).GetAudioClient(modelId).AsISpeechToTextClient();
        using var ms = new MemoryStream(wavBytes, writable: false);
        var res = await stt.GetTextAsync(ms, new SpeechToTextOptions { ModelId = modelId, SpeechLanguage = language }, ct).ConfigureAwait(true);
        return res.Text ?? string.Empty;
    }

    public async Task<byte[]> SynthesizeSpeech(string modelId, string text, string? voice = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        ArgumentNullException.ThrowIfNull(text);
        EnsureReady();

        var token = await TryReadOptionalTokenAsync(ct).ConfigureAwait(true);
        var tts = CreateOpenAiClient(Snapshot.Endpoint, token).GetAudioClient(modelId).AsITextToSpeechClient();
        var res = await tts.GetAudioAsync(text, string.IsNullOrWhiteSpace(voice) ? null : new TextToSpeechOptions { VoiceId = voice }, ct).ConfigureAwait(true);
        var data = res.Contents.OfType<DataContent>().FirstOrDefault(static c => !c.Data.IsEmpty);
        return data is null ? [] : Voice.VoiceAudioDecoder.DecodeToMonoPcm16(data, 24_000);
    }

    private void EnsureReady()
    {
        if (string.IsNullOrWhiteSpace(Snapshot.Endpoint) || Snapshot.Status == ConnectionStatus.Disconnected)
        {
            throw new InvalidOperationException($"Inference node '{Key.Connection}' is not connected.");
        }
    }

    private async Task<string?> TryReadOptionalTokenAsync(CancellationToken ct)
    {
        if (Snapshot.Secrets.Count == 0 || Snapshot.Status == ConnectionStatus.Disconnected)
        {
            return null;
        }

        // Zero-token rule: we cannot return raw token from UseCredentialAsync directly, so we only open inside internal helper calls.
        string? captured = null;
        _ = await UseCredentialAsync((cred, _) =>
        {
            var (_, _, token) = ParseBearerPayload(cred.Value, Snapshot.Endpoint, Snapshot.Title);
            captured = token;
            return Task.FromResult(true);
        }, ct).ConfigureAwait(true);
        return captured;
    }

    private OpenAIClient CreateOpenAiClient(string endpoint, string? bearerToken)
    {
        var http = (_egress ?? Egress.PublicOnly).Client(HttpClientName);
        http.Timeout = Timeout.InfiniteTimeSpan;
        var options = new OpenAIClientOptions
        {
            Endpoint = new Uri(NormalizeOpenAiV1Url(endpoint), UriKind.Absolute),
            Transport = new HttpClientPipelineTransport(http),
        };
        var key = string.IsNullOrWhiteSpace(bearerToken) ? "local" : bearerToken;
        return new OpenAIClient(new ApiKeyCredential(key), options);
    }

    private async Task<(ConnectionProbeOutcome Outcome, DiscoveredNodeModel[] Models, NodeCapabilities DetectedCapabilities, string Detail)> ProbeEndpointAsync(
        string endpoint,
        string? bearerToken,
        NodeCapabilities baseCapabilities,
        CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(ProbeTimeout);

        try
        {
            var v1Root = NormalizeOpenAiV1Url(endpoint);
            var modelsUri = new Uri(v1Root.TrimEnd('/') + "/models", UriKind.Absolute);
            using var request = new HttpRequestMessage(HttpMethod.Get, modelsUri);
            if (!string.IsNullOrWhiteSpace(bearerToken))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
            }

            var http = (_egress ?? Egress.PublicOnly).Client(HttpClientName);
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
            return (
                ConnectionProbeOutcome.Connected,
                models,
                mergedCaps,
                models.Length == 1 ? "1 model discovered" : $"{models.Length} models discovered");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Warn_probing_inference_node_at(_logger, ex, Key.Connection, endpoint);
            return (ConnectionProbeOutcome.Failing, [], baseCapabilities, ex.Message);
        }
    }

    internal static DiscoveredNodeModel[] ParseDiscoveredModels(string json, out NodeCapabilities detected)
    {
        detected = NodeCapabilities.None;
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        ModelsResponse? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize(json, OpenAiCompatJson.Default.ModelsResponse);
        }
        catch (JsonException)
        {
            return [];
        }

        if (parsed?.Data is not { Length: > 0 } entries)
        {
            return [];
        }

        var results = new List<DiscoveredNodeModel>(entries.Length);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry.Id) || !seen.Add(entry.Id.Trim()))
            {
                continue;
            }

            var rawId = entry.Id.Trim();
            var known = KnownModels.Find(rawId);
            var abilities = known?.Can ?? InferNodeModelAbilities(rawId);
            if (abilities.HasFlag(Abilities.Text)) { detected |= NodeCapabilities.Chat; }
            if (abilities.HasFlag(Abilities.Embed)) { detected |= NodeCapabilities.Embeddings; }
            if (abilities.HasFlag(Abilities.Hear)) { detected |= NodeCapabilities.Stt; }
            if (abilities.HasFlag(Abilities.Speak)) { detected |= NodeCapabilities.Tts; }
            if (abilities.HasFlag(Abilities.Talk)) { detected |= NodeCapabilities.Realtime; }

            results.Add(new DiscoveredNodeModel(
                Id: rawId,
                Name: known?.Name ?? rawId,
                Can: abilities,
                Tier: known?.Tier ?? InferTier(rawId),
                ContextWindowTokens: known?.ContextWindowTokens));
        }

        return [.. results];
    }

    internal static Abilities InferNodeModelAbilities(string modelId)
    {
        var lower = modelId.ToLowerInvariant();
        if (lower.Contains("embed", StringComparison.Ordinal)
            || lower.Contains("bge-", StringComparison.Ordinal)
            || lower.Contains("nv-embed", StringComparison.Ordinal)
            || lower.Contains("nomic-embed", StringComparison.Ordinal))
        {
            return Abilities.Embed;
        }

        if (lower.Contains("parakeet", StringComparison.Ordinal)
            || lower.Contains("canary", StringComparison.Ordinal)
            || lower.Contains("whisper", StringComparison.Ordinal)
            || lower.Contains("transcribe", StringComparison.Ordinal)
            || lower.Contains("asr", StringComparison.Ordinal))
        {
            return Abilities.Hear;
        }

        if (lower.Contains("magpie", StringComparison.Ordinal)
            || lower.Contains("fastpitch", StringComparison.Ordinal)
            || lower.Contains("kokoro", StringComparison.Ordinal)
            || lower.Contains("tts", StringComparison.Ordinal)
            || lower.Contains("orpheus", StringComparison.Ordinal))
        {
            return Abilities.Speak;
        }

        var chat = OpenAiCompatRuntime.InferAbilities(modelId);
        if (lower.Contains("deepseek-r1", StringComparison.Ordinal)
            || lower.Contains("qwq", StringComparison.Ordinal)
            || lower.Contains("nemotron", StringComparison.Ordinal)
            || lower.Contains("thinking", StringComparison.Ordinal))
        {
            chat |= Abilities.Reasoning;
        }

        if (lower.Contains("-vl", StringComparison.Ordinal)
            || lower.Contains("vision", StringComparison.Ordinal)
            || lower.Contains("pixtral", StringComparison.Ordinal))
        {
            chat |= Abilities.Vision;
        }

        return chat;
    }

    private static Tier InferTier(string modelId)
    {
        var lower = modelId.ToLowerInvariant();
        if (lower.Contains("70b", StringComparison.Ordinal)
            || lower.Contains("72b", StringComparison.Ordinal)
            || lower.Contains("120b", StringComparison.Ordinal)
            || lower.Contains("405b", StringComparison.Ordinal)
            || lower.Contains("deepseek-r1", StringComparison.Ordinal)
            || lower.Contains("nemotron-ultra", StringComparison.Ordinal))
        {
            return Tier.Deep;
        }

        if (lower.Contains("1b", StringComparison.Ordinal)
            || lower.Contains("3b", StringComparison.Ordinal)
            || lower.Contains("mini", StringComparison.Ordinal)
            || lower.Contains("nano", StringComparison.Ordinal)
            || lower.Contains("flash", StringComparison.Ordinal))
        {
            return Tier.Fast;
        }

        return Tier.Balanced;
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
        return trimmed.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : trimmed + "/v1";
    }

    private static bool IsPrivateOrLocalHost(string url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && (uri.IsLoopback
                || uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
                || uri.Host.EndsWith(".ts.net", StringComparison.OrdinalIgnoreCase)
                || uri.Host.StartsWith("10.", StringComparison.Ordinal)
                || uri.Host.StartsWith("192.168.", StringComparison.Ordinal)
                || uri.Host.StartsWith("100.", StringComparison.Ordinal));

    internal static (string Url, string Title, string? Token) ParseBearerPayload(string rawSecretValue, string fallbackUrl, string fallbackTitle)
    {
        if (string.IsNullOrWhiteSpace(rawSecretValue))
        {
            return (fallbackUrl, fallbackTitle, null);
        }

        var trimmed = rawSecretValue.Trim();
        if (trimmed.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(trimmed);
                var root = doc.RootElement;
                var url = root.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() ?? fallbackUrl : fallbackUrl;
                var title = root.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? fallbackTitle : fallbackTitle;
                var token = root.TryGetProperty("token", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : null;
                return (url, title, string.IsNullOrWhiteSpace(token) ? null : token.Trim());
            }
            catch (JsonException)
            {
                // Fall through: raw token string.
            }
        }

        return (fallbackUrl, fallbackTitle, trimmed);
    }

    private InferenceNodeView ToView(InferenceConnectionState s) => new(
        ConnectionId: Key.Connection,
        Title: string.IsNullOrWhiteSpace(s.Title) ? Key.Connection : s.Title,
        Endpoint: s.Endpoint,
        Kind: s.Kind,
        Status: s.Status,
        Capabilities: s.Capabilities,
        Models: s.DiscoveredModels ?? [],
        Detail: s.Detail ?? s.LastError,
        ProbedAt: s.LastProbedAt);

    private static List<ChatMessage> MapMessages(InferenceChatTurnMessage[] source)
    {
        var list = new List<ChatMessage>(source.Length);
        foreach (var msg in source)
        {
            var role = msg.Role.ToLowerInvariant() switch
            {
                "system" => ChatRole.System,
                "assistant" => ChatRole.Assistant,
                "tool" => ChatRole.Tool,
                _ => ChatRole.User,
            };

            if (role == ChatRole.Tool && !string.IsNullOrWhiteSpace(msg.CallId))
            {
                list.Add(new ChatMessage(ChatRole.Tool, [new FunctionResultContent(msg.CallId, msg.Text)]));
            }
            else if (role == ChatRole.Assistant && !string.IsNullOrWhiteSpace(msg.CallId) && !string.IsNullOrWhiteSpace(msg.ToolName))
            {
                Dictionary<string, object?>? args = null;
                if (!string.IsNullOrWhiteSpace(msg.ArgumentsJson))
                {
                    try { args = AiToolArgumentsJson.DeserializeObjectMap(msg.ArgumentsJson); }
                    catch (JsonException) { args = null; }
                }
                var contents = new List<AIContent>();
                if (!string.IsNullOrEmpty(msg.Text)) { contents.Add(new TextContent(msg.Text)); }
                contents.Add(new FunctionCallContent(msg.CallId, msg.ToolName, args));
                list.Add(new ChatMessage(ChatRole.Assistant, contents));
            }
            else
            {
                list.Add(new ChatMessage(role, msg.Text));
            }
        }

        return list;
    }

    private static AITool BuildSchemaOnlyTool(InferenceChatToolSpec spec)
    {
        JsonElement schema;
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(spec.ParametersJson) ? "{\"type\":\"object\"}" : spec.ParametersJson);
            schema = doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            using var doc = JsonDocument.Parse("{\"type\":\"object\"}");
            schema = doc.RootElement.Clone();
        }

        return new SchemaDeclarationFunction(spec.Name, spec.Description, schema);
    }

    private sealed partial class SchemaDeclarationFunction(string name, string description, JsonElement schema) : AIFunctionDeclaration
    {
        public override string Name => name;
        public override string Description => description;
        public override JsonElement JsonSchema => schema;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "probing inference node '{Value0}' at {endpoint}")]
    private static partial void Warn_probing_inference_node_at(ILogger logger, Exception exception, object Value0, string endpoint);
}
