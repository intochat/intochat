using System.Text.Json.Serialization;
using IntoChat.Contracts;
using IntoChat.Sdk.AI.Media;
using Orleans.Concurrency;

namespace IntoChat.Sdk.AI;

[JsonConverter(typeof(JsonStringEnumConverter<AiModality>))]
public enum AiModality
{
    Chat = 0,
    VoiceToText = 1,
    TextToVoice = 2,
    VoiceToVoice = 3,
    ImageGen = 4,
    Embedding = 5,
}

[GenerateSerializer, Immutable, Alias("ai.model-mode-descriptor")]
public sealed record ModelModeDescriptorDto(
    [property: Id(0)] string ModeId,
    [property: Id(1)] string DisplayName,
    [property: Id(2)] AiModality Modality,
    [property: Id(3)] string ModelId,
    [property: Id(4)] string EngineLabel,
    [property: Id(5)] bool IsReady,
    [property: Id(6)] bool IsUncensored = false,
    [property: Id(7)] string? Summary = null);

[GenerateSerializer, Immutable, Alias("ai.model-fabric-capabilities")]
public sealed record ModelFabricCapabilitiesDto(
    [property: Id(0)] string ActiveBackingLabel,
    [property: Id(1)] ModelModeDescriptorDto[] Modes,
    [property: Id(2)] string? ClusterSummary = null);

[GenerateSerializer, Immutable, Alias("ai.fabric-chat-request")]
public sealed record FabricChatRequest(
    [property: Id(0)] string Prompt,
    [property: Id(1)] ModelRole Role = ModelRole.Medium,
    [property: Id(2)] ModelId? ExplicitModel = null,
    [property: Id(3)] string? SystemPrompt = null,
    [property: Id(4)] byte[]? ImageBytes = null,
    [property: Id(5)] string MediaType = "image/png",
    [property: Id(6)] int? MaxOutputTokens = null,
    [property: Id(7)] float? Temperature = null);

[GenerateSerializer, Immutable, Alias("ai.voice-session-config")]
public sealed record VoiceSessionConfig(
    [property: Id(0)] string SessionId,
    [property: Id(1)] string? VoiceId = null,
    [property: Id(2)] string? Language = null,
    [property: Id(3)] bool EnableBargeIn = true,
    [property: Id(4)] string? PreferredBackend = null);

[GenerateSerializer, Immutable, Alias("ai.voice-session-handle")]
public sealed record VoiceSessionHandle(
    [property: Id(0)] string SessionId,
    [property: Id(1)] string PipelineLabel,
    [property: Id(2)] bool Ready,
    [property: Id(3)] string? EndpointUrl = null);

/// <summary>
/// Host DI port implemented by <c>IntoChat.Software.Perception</c> and consumed by <see cref="IModelFabric"/>
/// without introducing cross-software project references.
/// </summary>
public interface IPerceptionPort
{
    Task<TranscriptResult> TranscribeAsync(AudioClip clip, SttOptions? options = null, CancellationToken ct = default);

    IAsyncEnumerable<TranscriptDelta> StreamTranscribeAsync(
        IAsyncEnumerable<ReadOnlyMemory<byte>> pcm16Stream,
        SttOptions? options = null,
        CancellationToken ct = default);

    IAsyncEnumerable<AudioChunk> SynthesizeAsync(string text, TtsOptions? options = null, CancellationToken ct = default);

    Task<VoiceSessionHandle> OpenVoiceSessionAsync(VoiceSessionConfig config, CancellationToken ct = default);

    Task<float[][]> EmbedAsync(IReadOnlyList<string> inputs, int? targetDimensions = null, CancellationToken ct = default);

    Task<ModelModeDescriptorDto[]> DescribeModesAsync(CancellationToken ct = default);
}

[NeuronAlias(TypeName, Formerly = ["os.ai.light", "os.ai.medium", "os.ai.hard", "os.ai.vision", "os.ai.hear", "os.ai.speak", "os.ai.talk", "os.ai.embed"]), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IModelFabric : INeuron
{
    public const string TypeName = "os.ai.fabric";
    public const string DefaultKey = "default";

    [ReadOnly]
    Task<ModelFabricCapabilitiesDto> DescribeCapabilitiesAsync(CancellationToken ct = default);

    Task<ModelReply> CompleteAsync(FabricChatRequest request, CancellationToken ct = default);

    IAsyncEnumerable<ModelDelta> StreamAsync(FabricChatRequest request, CancellationToken ct = default);

    Task<string> ClassifyJsonAsync(
        string prompt,
        string jsonSchema,
        string? systemPrompt = null,
        ModelRole role = ModelRole.Light,
        CancellationToken ct = default);

    Task<TranscriptResult> TranscribeAsync(AudioClip clip, SttOptions? options = null, CancellationToken ct = default);

    IAsyncEnumerable<TranscriptDelta> StreamTranscribeAsync(
        IAsyncEnumerable<ReadOnlyMemory<byte>> pcm16Stream,
        SttOptions? options = null,
        CancellationToken ct = default);

    IAsyncEnumerable<AudioChunk> SynthesizeAsync(string text, TtsOptions? options = null, CancellationToken ct = default);

    Task<VoiceSessionHandle> OpenVoiceSessionAsync(VoiceSessionConfig config, CancellationToken ct = default);

    Task<ImageGenerationResult> GenerateImageAsync(ImageGenerationRequest request, CancellationToken ct = default);

    Task<float[][]> EmbedAsync(IReadOnlyList<string> inputs, int? targetDimensions = null, CancellationToken ct = default);
}
