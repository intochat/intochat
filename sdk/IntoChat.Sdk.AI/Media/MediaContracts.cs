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

[GenerateSerializer, Immutable, Alias("ai.media.payload")]
public sealed record MediaPayload(
    [property: Id(0)] byte[] Content,
    [property: Id(1)] string MediaType);

[GenerateSerializer, Immutable, Alias("ai.media.image-request")]
public sealed record ImageGenerationRequest(
    [property: Id(0)] string Prompt,
    [property: Id(1)] string? Size = null,
    [property: Id(2)] string? Model = null);

[GenerateSerializer, Immutable, Alias("ai.media.image-result")]
public sealed record ImageGenerationResult(
    [property: Id(0)] Guid OperationId,
    [property: Id(1)] MediaPayload Image,
    [property: Id(2)] string Model);

public sealed record EmbeddingRequest(string[] Inputs);
public sealed record EmbeddingResult(Guid OperationId, float[][] Vectors);
public sealed record GeneratedUiImage(byte[] Content, string MediaType, string Model);

[Signal("ai.media.ImageGenerated")] public sealed record ImageGenerated(Guid OperationId, string Model) : Signal;
[Signal("ai.media.EmbeddingsGenerated")] public sealed record EmbeddingsGenerated(Guid OperationId, int Count) : Signal;
[Signal("ai.media.SpeechRecognized")] public sealed record SpeechRecognized(Guid OperationId, string Model) : Signal;
[Signal("ai.media.SpeechSynthesized")] public sealed record SpeechSynthesized(Guid OperationId, string Model) : Signal;
[Signal("ai.media.MediaOperationFailed")] public sealed record MediaOperationFailed(Guid OperationId, MediaOperation Operation, string Code) : Signal;
