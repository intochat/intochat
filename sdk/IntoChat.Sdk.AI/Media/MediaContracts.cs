using Orleans;
using Orleans.Concurrency;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sdk.AI.Media;

public enum MediaOperation { ImageGeneration, Embedding, SpeechRecognition, SpeechSynthesis }

public sealed record MediaCapabilities(
    MediaOperation Operation,
    bool Available,
    int MaxPayloadBytes,
    string? UnavailableReason = null,
    int MaxTextCharacters = 32_768,
    int MaxBatchItems = 1);

public sealed record MediaPayload(byte[] Content, string MediaType);
public sealed record ImageGenerationRequest(string Prompt);
public sealed record ImageGenerationResult(Guid OperationId, MediaPayload Image, string Model);
public sealed record EmbeddingRequest(string[] Inputs);
public sealed record EmbeddingResult(Guid OperationId, float[][] Vectors);
public sealed record GeneratedUiImage(byte[] Content, string MediaType, string Model);

public interface IImageGeneration
{
    Task<GeneratedUiImage> GenerateAsync(string prompt, CancellationToken cancellationToken);
}

[NeuronAlias("ai.media.IImageGenerator"), DefaultNeuronType("imagegeneratorneuron")]
public interface IImageGenerator
{
    [ReadOnly] Task<MediaCapabilities> Describe();
    [ResponseTimeout("00:10:00")] Task<ImageGenerationResult> Generate(ImageGenerationRequest request, CancellationToken cancellationToken = default);
}

[NeuronAlias("ai.media.IEmbeddingModel"), DefaultNeuronType("embeddingneuron")]
public interface IEmbeddingModel
{
    [ReadOnly] Task<MediaCapabilities> Describe();
    [ResponseTimeout("00:10:00")] Task<EmbeddingResult> Embed(EmbeddingRequest request, CancellationToken cancellationToken = default);
}

[Signal("ai.media.ImageGenerated")] public sealed record ImageGenerated(Guid OperationId, string Model) : Signal;
[Signal("ai.media.EmbeddingsGenerated")] public sealed record EmbeddingsGenerated(Guid OperationId, int Count) : Signal;
[Signal("ai.media.SpeechRecognized")] public sealed record SpeechRecognized(Guid OperationId, string Model) : Signal;
[Signal("ai.media.SpeechSynthesized")] public sealed record SpeechSynthesized(Guid OperationId, string Model) : Signal;
[Signal("ai.media.MediaOperationFailed")] public sealed record MediaOperationFailed(Guid OperationId, MediaOperation Operation, string Code) : Signal;
