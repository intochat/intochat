using System.ClientModel;
using System.ClientModel.Primitives;
using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Neurons;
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

[Neuron(IInferenceConnection.ConnectorId, State = "ai.inference-node")]
internal sealed partial class InferenceConnectionNeuron : ConnectionNeuron<InferenceConnectionState>, IInferenceConnection
{
    internal const string HttpClientName = "IntoChat.OS.Modules.AI.InferenceNode";
    private readonly IEgress? _egress;
    private readonly ILogger _logger;

    public InferenceConnectionNeuron() : this(null, null) { }

    [ActivatorUtilitiesConstructor]
    public InferenceConnectionNeuron(IEgress? egress = null, ILogger<InferenceConnectionNeuron>? logger = null)
    {
        _egress = egress;
        _logger = (ILogger?)logger ?? NullLogger<InferenceConnectionNeuron>.Instance;
    }

    public Task<InferenceNodeView> ReadNode(CancellationToken ct = default) => Task.FromResult(ToView(Snapshot));

    public async Task<InferenceNodeView> ConfigureNode(InferenceNodeConfig config, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        var normalizedEndpoint = InferenceNodeProbeService.NormalizeBaseUrl(config.Endpoint);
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

        var token = await TryReadOptionalTokenAsync(ct).ConfigureAwait(true);
        var probe = await InferenceNodeProbeService.ProbeEndpointAsync(_egress, Key.Connection, normalizedEndpoint, token, pending.Capabilities, _logger, ct).ConfigureAwait(true);
        var now = (ServiceProvider.GetService<TimeProvider>() ?? Context.Time).GetUtcNow();
        return await RecordConfigureOutcomeAsync(pending, probe, title, normalizedEndpoint, now).ConfigureAwait(true);
    }

    private async Task<InferenceNodeView> RecordConfigureOutcomeAsync(
        InferenceConnectionState pending,
        (ConnectionProbeOutcome Outcome, DiscoveredNodeModel[] Models, NodeCapabilities DetectedCapabilities, string Detail) probe,
        string title,
        string normalizedEndpoint,
        DateTimeOffset now)
    {
        var next = probe.Outcome == ConnectionProbeOutcome.Connected
            ? pending with { Status = ConnectionStatus.Connected, DiscoveredModels = probe.Models, Capabilities = probe.DetectedCapabilities, LastProbedAt = now, Detail = probe.Detail, LastError = null }
            : pending with { Status = probe.Outcome == ConnectionProbeOutcome.Expired ? ConnectionStatus.Expired : ConnectionStatus.Failing, LastProbedAt = now, Detail = probe.Detail, LastError = probe.Detail };

        Signal stateSignal = probe.Outcome == ConnectionProbeOutcome.Connected
            ? new ConnectionConnected(Key.Connector, Key.Connection, next.AuthMethodId, title, now)
            : new ConnectionFailing(Key.Connector, Key.Connection, probe.Detail ?? "Probe failed.", now);
        await Record(next, stateSignal).ConfigureAwait(true);
        await PublishAsync(new ConnectionDescribed(Key.Connector, Key.Connection, title, normalizedEndpoint, next.DiscoveredModels.Length)).ConfigureAwait(true);
        await PublishAsync(new InferenceNodeChanged(ToView(next))).ConfigureAwait(true);
        return ToView(next);
    }

    protected override async Task OnConnectedAsync()
    {
        var extracted = await UseCredentialAsync((credential, _) =>
        {
            var (url, title, _) = InferenceNodeProtocolMapper.ParseBearerPayload(credential.Value, Snapshot.Endpoint, Snapshot.Title);
            return Task.FromResult((Url: url, Title: title));
        }, CancellationToken.None).ConfigureAwait(true);

        var endpoint = string.IsNullOrWhiteSpace(extracted.Url) ? Snapshot.Endpoint : InferenceNodeProbeService.NormalizeBaseUrl(extracted.Url);
        var title = string.IsNullOrWhiteSpace(extracted.Title) ? (string.IsNullOrWhiteSpace(Snapshot.Title) ? Key.Connection : Snapshot.Title) : extracted.Title;
        var kind = Snapshot.Kind == InferenceNodeKind.CloudProvider && InferenceNodeProbeService.IsPrivateOrLocalHost(endpoint)
            ? InferenceNodeKind.RemoteCluster
            : Snapshot.Kind;
        var updated = Snapshot with { Endpoint = endpoint, Title = title, Kind = kind };
        await SaveQuietly(updated).ConfigureAwait(true);
        await PublishAsync(new ConnectionDescribed(Key.Connector, Key.Connection, title, endpoint, updated.DiscoveredModels.Length)).ConfigureAwait(true);
    }

    protected override async Task<ConnectionProbeResult> ProbeAsync(Credential credential, CancellationToken ct)
    {
        var (url, title, token) = InferenceNodeProtocolMapper.ParseBearerPayload(credential.Value, Snapshot.Endpoint, Snapshot.Title);
        var endpoint = InferenceNodeProbeService.NormalizeBaseUrl(string.IsNullOrWhiteSpace(url) ? Snapshot.Endpoint : url);
        var resolvedTitle = string.IsNullOrWhiteSpace(title) ? Key.Connection : title;
        var probe = await InferenceNodeProbeService.ProbeEndpointAsync(_egress, Key.Connection, endpoint, token, Snapshot.Capabilities, _logger, ct).ConfigureAwait(true);

        if (probe.Outcome == ConnectionProbeOutcome.Connected)
        {
            var next = Snapshot with { Endpoint = endpoint, Title = resolvedTitle, DiscoveredModels = probe.Models, Capabilities = probe.DetectedCapabilities, LastError = null };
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
        var options = InferenceNodeProtocolMapper.BuildChatOptions(request.ModelId, request.MaxOutputTokens, request.Temperature, request.Tools);
        var response = await client.GetResponseAsync(InferenceNodeProtocolMapper.MapMessages(request.Messages), options, ct).ConfigureAwait(true);
        var toolCalls = InferenceNodeProtocolMapper.ToWireToolCalls(response.Messages.SelectMany(static m => m.Contents.OfType<FunctionCallContent>()));
        return new InferenceChatReply(response.Text ?? string.Empty, toolCalls, response.Usage?.InputTokenCount, response.Usage?.OutputTokenCount);
    }

    public async IAsyncEnumerable<InferenceChatStreamUpdate> StreamChat(
        InferenceChatRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ModelId);
        EnsureReady();

        var token = await TryReadOptionalTokenAsync(ct).ConfigureAwait(true);
        var client = CreateOpenAiClient(Snapshot.Endpoint, token).GetChatClient(request.ModelId).AsIChatClient();
        var options = InferenceNodeProtocolMapper.BuildChatOptions(request.ModelId, request.MaxOutputTokens, request.Temperature, request.Tools);
        await foreach (var update in client.GetStreamingResponseAsync(InferenceNodeProtocolMapper.MapMessages(request.Messages), options, ct).ConfigureAwait(true))
        {
            var calls = InferenceNodeProtocolMapper.ToWireToolCalls(update.Contents.OfType<FunctionCallContent>());
            var usage = update.Contents.OfType<UsageContent>().FirstOrDefault()?.Details;
            if (!string.IsNullOrEmpty(update.Text) || calls.Length > 0 || usage is not null)
            {
                yield return new InferenceChatStreamUpdate(string.IsNullOrEmpty(update.Text) ? null : update.Text, calls.Length > 0 ? calls : null, usage?.InputTokenCount, usage?.OutputTokenCount);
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
        return data is null ? [] : DefaultPcmAudioFallback.Decode(data, ServiceProvider.GetService<IPcmAudioDecoder>(), 24_000);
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
        if (Snapshot.Secrets.Count == 0 || Snapshot.Status == ConnectionStatus.Disconnected) { return null; }
        string? captured = null;
        _ = await UseCredentialAsync((cred, _) =>
        {
            captured = InferenceNodeProtocolMapper.ParseBearerPayload(cred.Value, Snapshot.Endpoint, Snapshot.Title).Token;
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
            Endpoint = new Uri(InferenceNodeProbeService.NormalizeOpenAiV1Url(endpoint), UriKind.Absolute),
            Transport = new HttpClientPipelineTransport(http),
        };
        return new OpenAIClient(new ApiKeyCredential(string.IsNullOrWhiteSpace(bearerToken) ? "local" : bearerToken), options);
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
}
