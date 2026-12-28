using System.Runtime.CompilerServices;
using System.Text.Json;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.Orleans;
using IntoChat.Software.Assistant.Internal.Providers;
using Microsoft.Extensions.AI;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Assistant.Internal;

internal abstract class TextModelBase(IProviderChatClientFactory clientFactory) : Neuron, ITextModel
{
    protected abstract ModelRole Role { get; }

    public async Task<ModelReply> AskAsync(ModelPrompt request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Prompt);
        var router = await TryReadRouterAsync(ct);
        var (client, modelId) = await clientFactory.CreateAsync(Id.Brain, Role, explicitModel: null, router, ct);
        var messages = BuildMessages(request);
        var options = BuildChatOptions(request);
        var response = await client.GetResponseAsync(messages, options, cancellationToken: ct);
        var reasoning = string.Concat(response.Messages.SelectMany(static m => m.Contents).OfType<TextReasoningContent>().Select(static r => r.Text));
        return new ModelReply(response.Text ?? string.Empty, modelId, string.IsNullOrEmpty(reasoning) ? null : reasoning);
    }

    public async IAsyncEnumerable<ModelDelta> StreamAsync(
        ModelPrompt request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Prompt);
        var router = await TryReadRouterAsync(ct);
        var (client, modelId) = await clientFactory.CreateAsync(Id.Brain, Role, explicitModel: null, router, ct);
        var messages = BuildMessages(request);
        var options = BuildChatOptions(request);

        await foreach (var update in client.GetStreamingResponseAsync(messages, options, cancellationToken: ct))
        {
            foreach (var content in update.Contents)
            {
                if (content is TextReasoningContent reasoning && !string.IsNullOrEmpty(reasoning.Text))
                {
                    yield return new ModelDelta(reasoning.Text, IsReasoning: true, ModelId: modelId);
                }
                else if (content is TextContent text && !string.IsNullOrEmpty(text.Text))
                {
                    yield return new ModelDelta(text.Text, IsReasoning: false, ModelId: modelId);
                }
            }
        }
    }

    public async Task<string> ClassifyJsonAsync(string prompt, string jsonSchema, string? systemPrompt = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        var router = await TryReadRouterAsync(ct);
        var (client, _) = await clientFactory.CreateAsync(Id.Brain, Role, explicitModel: null, router, ct);
        var combinedSystem = string.IsNullOrWhiteSpace(systemPrompt)
            ? $"Respond ONLY with valid JSON matching this schema:\n{jsonSchema}"
            : $"{systemPrompt}\n\nRespond ONLY with valid JSON matching this schema:\n{jsonSchema}";

        var messages = new List<ChatMessage>(2)
        {
            new(ChatRole.System, combinedSystem),
            new(ChatRole.User, prompt),
        };

        ChatOptions? chatOptions = null;
        if (TryParseJsonSchema(jsonSchema, out var schemaElement))
        {
            chatOptions = new ChatOptions
            {
                ResponseFormat = ChatResponseFormat.ForJsonSchema(
                    schemaElement,
                    schemaName: "classification_result",
                    schemaDescription: "Structured JSON classification result"),
            };
        }

        var response = await client.GetResponseAsync(messages, chatOptions, cancellationToken: ct);
        return response.Text ?? string.Empty;
    }

    public async Task<ResolvedModelInfo> DescribeAsync(CancellationToken ct = default)
    {
        var router = await TryReadRouterAsync(ct);
        var binding = router?.RoleBindings?.FirstOrDefault(b => b.Role == Role);
        return binding is { IsReady: true }
            ? new ResolvedModelInfo(
                binding.ResolvedModelId,
                binding.ResolvedDisplayName,
                $"{Role} · {binding.EngineLabel}",
                IsLocal: binding.EngineLabel is "Ollama" or "Local")
            : new ResolvedModelInfo(
                $"intochat/{Role.ToString().ToLowerInvariant()}",
                $"{Role} Model",
                "Not configured",
                IsLocal: false);
    }

    private static List<ChatMessage> BuildMessages(ModelPrompt request)
    {
        var messages = new List<ChatMessage>(2);
        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
        {
            messages.Add(new ChatMessage(ChatRole.System, request.SystemPrompt));
        }

        messages.Add(new ChatMessage(ChatRole.User, request.Prompt));
        return messages;
    }

    private static ChatOptions? BuildChatOptions(ModelPrompt request)
        => request.MaxOutputTokens is null && request.Temperature is null
            ? null
            : new ChatOptions
            {
                MaxOutputTokens = request.MaxOutputTokens,
                Temperature = request.Temperature,
            };

    private static bool TryParseJsonSchema(string? jsonSchema, out JsonElement schemaElement)
    {
        schemaElement = default;
        if (string.IsNullOrWhiteSpace(jsonSchema))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(jsonSchema);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            schemaElement = doc.RootElement.Clone();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private async Task<ProviderRouterSnapshotDto?> TryReadRouterAsync(CancellationToken ct)
    {
        try
        {
            return await Get<IModelRegistry>(this.PeerId<IModelRegistry>(IModelRegistry.DefaultKey)).ReadRouterAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }
}

[GrainType(ILightModel.TypeName)]
internal sealed class LightModel(IProviderChatClientFactory clientFactory) : TextModelBase(clientFactory), ILightModel
{
    protected override ModelRole Role => ModelRole.Light;
}

[GrainType(IMediumModel.TypeName)]
internal sealed class MediumModel(IProviderChatClientFactory clientFactory) : TextModelBase(clientFactory), IMediumModel
{
    protected override ModelRole Role => ModelRole.Medium;
}

[GrainType(IHardModel.TypeName)]
internal sealed class HardModel(IProviderChatClientFactory clientFactory) : TextModelBase(clientFactory), IHardModel
{
    protected override ModelRole Role => ModelRole.Hard;
}

[GrainType(IVisionModel.TypeName)]
internal sealed class VisionModel(IProviderChatClientFactory clientFactory) : Neuron, IVisionModel
{
    public async Task<ModelReply> InspectAsync(VisionPrompt request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Prompt);
        var (client, modelId) = await clientFactory.CreateAsync(Id.Brain, ModelRole.Vision, explicitModel: null, routerSnapshot: null, ct);
        var messages = new List<ChatMessage>(2);
        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
        {
            messages.Add(new ChatMessage(ChatRole.System, request.SystemPrompt));
        }

        messages.Add(new ChatMessage(ChatRole.User, [new TextContent(request.Prompt), new DataContent(request.ImageBytes, request.MediaType)]));
        var response = await client.GetResponseAsync(messages, cancellationToken: ct);
        return new ModelReply(response.Text ?? string.Empty, modelId);
    }
}

[GrainType(IHearModel.TypeName)]
internal sealed class HearModel(ISpeechToTextClient? sttClient = null) : Neuron, IHearModel
{
    public async Task<TranscriptResult> TranscribeAsync(AudioClip clip, SttOptions? options = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(clip);
        if (sttClient is null)
        {
            throw new InvalidOperationException("No ISpeechToTextClient is registered for IHearModel.");
        }

        using var stream = new MemoryStream(clip.Bytes, writable: false);
        var sttOptions = options is null ? null : new SpeechToTextOptions { SpeechLanguage = options.Language };
        var result = await sttClient.GetTextAsync(stream, sttOptions, ct);
        return new TranscriptResult(result.Text ?? string.Empty, options?.Language, result.ModelId);
    }

    public async IAsyncEnumerable<TranscriptDelta> StreamTranscribeAsync(
        IAsyncEnumerable<ReadOnlyMemory<byte>> pcm16Stream,
        SttOptions? options = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        using var buffer = new MemoryStream();
        await foreach (var chunk in pcm16Stream.WithCancellation(ct))
        {
            buffer.Write(chunk.Span);
        }

        var transcript = await TranscribeAsync(new AudioClip(buffer.ToArray()), options, ct);
        yield return new TranscriptDelta(transcript.Text, IsFinal: true, Language: transcript.Language);
    }
}

[GrainType(ISpeakModel.TypeName)]
internal sealed class SpeakModel(ITtsSynthesizer? tts = null) : Neuron, ISpeakModel
{
    public async IAsyncEnumerable<AudioChunk> StreamSpeakAsync(
        string text,
        TtsOptions? options = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (tts is null)
        {
            throw new InvalidOperationException("No ITtsSynthesizer is registered for ISpeakModel.");
        }

        await foreach (var chunk in tts.StreamSynthesizeAsync(text, options, ct))
        {
            yield return chunk;
        }
    }
}

[GrainType(ITalkModel.TypeName)]
internal sealed class TalkModel : Neuron, ITalkModel
{
    public Task<TalkSessionHandle> OpenSessionAsync(TalkSessionConfig config, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        return Task.FromResult(new TalkSessionHandle(config.SessionId, "cascaded-local", Ready: true));
    }
}

[GrainType(IEmbedModel.TypeName)]
internal sealed class EmbedModel(IEmbeddingGenerator<string, Embedding<float>>? embedder = null) : Neuron, IEmbedModel
{
    public async Task<float[][]> EmbedBatchAsync(IReadOnlyList<string> inputs, int? targetDimensions = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        if (embedder is null)
        {
            throw new InvalidOperationException("No IEmbeddingGenerator<string, Embedding<float>> is registered for IEmbedModel.");
        }

        var options = targetDimensions is { } dims ? new EmbeddingGenerationOptions { Dimensions = dims } : null;
        var results = await embedder.GenerateAsync(inputs, options, ct);
        return [.. results.Select(static e => e.Vector.ToArray())];
    }
}

[GenerateSerializer, Alias("assistant.model-transfer-state")]
internal sealed class ModelTransferState
{
    [Id(0)] public ModelId ModelId { get; set; }
    [Id(1)] public TransferPhase Phase { get; set; } = TransferPhase.Queued;
    [Id(2)] public long BytesReceived { get; set; }
    [Id(3)] public long TotalBytes { get; set; }
    [Id(4)] public string? ETag { get; set; }
    [Id(5)] public bool PromoteWhenReady { get; set; }
    [Id(6)] public string? Error { get; set; }
    [Id(7)] public DateTimeOffset UpdatedUtc { get; set; }
}

[GrainType(IModelTransfer.TypeName)]
internal sealed class ModelTransfer(
    [PersistentState("model-transfer", "brain-state")] IPersistentState<ModelTransferState> state,
    TimeProvider clock) : Neuron<ModelTransferState>(state), IModelTransfer
{
    public Task<TransferSnapshot> ReadAsync(CancellationToken ct = default)
        => Task.FromResult(ToSnapshot());

    public async Task<TransferSnapshot> EnqueueAsync(ModelId modelId, bool promoteWhenReady = false, CancellationToken ct = default)
    {
        if (State.Phase is TransferPhase.Downloading or TransferPhase.Ready && State.ModelId == modelId)
        {
            return ToSnapshot();
        }

        State.ModelId = modelId;
        State.Phase = TransferPhase.Queued;
        State.PromoteWhenReady = promoteWhenReady;
        State.Error = null;
        State.UpdatedUtc = clock.GetUtcNow();
        await Save(State, []);
        return ToSnapshot();
    }

    public async Task PauseAsync(CancellationToken ct = default)
    {
        State.Phase = TransferPhase.Paused;
        State.UpdatedUtc = clock.GetUtcNow();
        await Save(State, []);
    }

    public async Task ResumeAsync(CancellationToken ct = default)
    {
        if (State.Phase == TransferPhase.Paused)
        {
            State.Phase = TransferPhase.Queued;
            State.UpdatedUtc = clock.GetUtcNow();
            await Save(State, []);
        }
    }

    public async Task CancelAsync(CancellationToken ct = default)
    {
        State.Phase = TransferPhase.Cancelled;
        State.UpdatedUtc = clock.GetUtcNow();
        await Save(State, []);
    }

    public async Task ReportCheckpointAsync(
        long bytesReceived,
        long totalBytes,
        string? etag,
        TransferPhase phase,
        string? error,
        CancellationToken ct = default)
    {
        State.BytesReceived = bytesReceived;
        State.TotalBytes = totalBytes;
        State.ETag = etag;
        State.Phase = phase;
        State.Error = error;
        State.UpdatedUtc = clock.GetUtcNow();
        await Save(State, []);
    }

    private TransferSnapshot ToSnapshot() => new(
        State.ModelId,
        State.Phase,
        State.BytesReceived,
        State.TotalBytes,
        State.ETag,
        State.PromoteWhenReady,
        State.Error,
        State.UpdatedUtc);
}

[GrainType(IModelProvisioner.TypeName)]
internal sealed class ModelProvisioner : Neuron, IModelProvisioner
{
    public Task<HardwareCapabilityProfile> ProbeHardwareAsync(CancellationToken ct = default)
    {
        var ram = Math.Max(8L * 1024 * 1024 * 1024, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);
        return Task.FromResult(new HardwareCapabilityProfile(ram, 0L, 0L, [Accelerator.Cpu], RecommendedTier: 1));
    }

    public async Task<DownloadJob> EnsureInstalledAsync(ModelId modelId, bool promoteRoleWhenReady = false, CancellationToken ct = default)
    {
        var transfer = Get<IModelTransfer>(new NeuronId(Id.Brain, IModelTransfer.TypeName, $"transfer/{modelId.Value}"));
        var snap = await transfer.EnqueueAsync(modelId, promoteRoleWhenReady, ct);
        return new DownloadJob(snap.ModelId, (DownloadState)(int)snap.Phase, snap.BytesReceived, snap.TotalBytes, snap.PromoteWhenReady, snap.Error);
    }

    public Task PauseAsync(ModelId modelId, CancellationToken ct = default)
        => Get<IModelTransfer>(new NeuronId(Id.Brain, IModelTransfer.TypeName, $"transfer/{modelId.Value}")).PauseAsync(ct);

    public Task ResumeAsync(ModelId modelId, CancellationToken ct = default)
        => Get<IModelTransfer>(new NeuronId(Id.Brain, IModelTransfer.TypeName, $"transfer/{modelId.Value}")).ResumeAsync(ct);

    public Task UninstallAsync(ModelId modelId, CancellationToken ct = default)
        => Get<IModelTransfer>(new NeuronId(Id.Brain, IModelTransfer.TypeName, $"transfer/{modelId.Value}")).CancelAsync(ct);

    public Task<DownloadJob> ImportOfflinePackAsync(string packFilePath, CancellationToken ct = default)
        => Task.FromResult(new DownloadJob(new ModelId(Path.GetFileNameWithoutExtension(packFilePath)), DownloadState.Queued, 0, 0));
}

internal static class StructuredJsonClassifier
{
    internal static bool TryDeserialize<T>(string json, JsonSerializerOptions options, out T? result)
    {
        if (string.IsNullOrWhiteSpace(json) || !options.TryGetTypeInfo<T>(out var typeInfo) || typeInfo is null)
        {
            result = default;
            return false;
        }

        try
        {
            result = JsonSerializer.Deserialize(json, typeInfo);
            return result is not null;
        }
        catch (JsonException)
        {
            result = default;
            return false;
        }
    }
}
