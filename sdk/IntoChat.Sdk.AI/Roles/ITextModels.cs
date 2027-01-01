using IntoChat.Contracts;
using Orleans.Concurrency;

namespace IntoChat.Sdk.AI;

[GenerateSerializer, Immutable, Alias("ai.model-prompt")]
public sealed record ModelPrompt(
    [property: Id(0)] string Prompt,
    [property: Id(1)] string? SystemPrompt = null,
    [property: Id(2)] int? MaxOutputTokens = null,
    [property: Id(3)] float? Temperature = null);

[GenerateSerializer, Immutable, Alias("ai.vision-prompt")]
public sealed record VisionPrompt(
    [property: Id(0)] string Prompt,
    [property: Id(1)] byte[] ImageBytes,
    [property: Id(2)] string MediaType = "image/png",
    [property: Id(3)] string? SystemPrompt = null);

[GenerateSerializer, Immutable, Alias("ai.model-reply")]
public sealed record ModelReply(
    [property: Id(0)] string Text,
    [property: Id(1)] string ModelId,
    [property: Id(2)] string? Reasoning = null);

[GenerateSerializer, Immutable, Alias("ai.model-delta")]
public sealed record ModelDelta(
    [property: Id(0)] string Text,
    [property: Id(1)] bool IsReasoning = false,
    [property: Id(2)] string? ModelId = null);

[GenerateSerializer, Immutable, Alias("ai.resolved-model-info")]
public sealed record ResolvedModelInfo(
    [property: Id(0)] string ModelId,
    [property: Id(1)] string DisplayName,
    [property: Id(2)] string RuntimeLabel,
    [property: Id(3)] bool IsLocal);
