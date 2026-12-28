using System.Text.Json.Serialization;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;

namespace IntoChat.Sdk.AI.Inference;

public sealed record AiMessage(string Role, IReadOnlyList<AiContent> Content)
{
    public IReadOnlyList<AiContent> Content { get; init; } = [.. Content];

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SenderIdentity? Sender { get; init; }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$content")]
[JsonDerivedType(typeof(AiText), "text")]
[JsonDerivedType(typeof(AiReasoning), "reasoning")]
[JsonDerivedType(typeof(AiImage), "image")]
[JsonDerivedType(typeof(AiAudio), "audio")]
[JsonDerivedType(typeof(AiBinary), "binary")]
[JsonDerivedType(typeof(AiToolCall), "tool-call")]
[JsonDerivedType(typeof(AiToolResult), "tool-result")]
public abstract record AiContent;
public sealed record AiText(string Text) : AiContent;
public sealed record AiReasoning(string Text) : AiContent;
public sealed record AiImage(string Uri, string? MediaType = null) : AiContent;
public sealed record AiAudio(string Uri, string? MediaType = null) : AiContent;
public sealed record AiBinary(ReadOnlyMemory<byte> Data, string MediaType) : AiContent;
public sealed record AiToolCall(string CallId, string Name, string ArgumentsJson) : AiContent;
public sealed record AiToolResult(string CallId, string ResultJson) : AiContent;
public sealed record InferenceTool(string Name, string Description, string ParametersJson);

[GenerateSerializer, Alias("ai.inference.options")]
public sealed record InferenceOptions(
    [property: Id(0)] float? Temperature = null,
    [property: Id(1)] float? TopP = null,
    [property: Id(2)] int? MaxOutputTokens = null,
    [property: Id(3)] string? Reasoning = null,
    [property: Id(4)] Dictionary<string, string>? ProviderOptions = null,
    [property: Id(5)] string? ResponseSchemaJson = null,
    [property: Id(6)] ProviderInferenceOptions? Provider = null);

public sealed record InferenceRequest(
    IReadOnlyList<AiMessage> Messages, ModelSelection? Model = null,
    InferenceOptions? Options = null, IReadOnlyList<InferenceTool>? Tools = null);

public sealed record InferenceUsage(long? InputTokens, long? OutputTokens, long? TotalTokens);

public sealed record InferenceResult(
    IReadOnlyList<AiMessage> Messages, string? FinishReason, InferenceUsage? Usage, string? ResponseId, string Model);

public sealed record InferenceUpdate(
    string? Role, IReadOnlyList<AiContent> Content, string? FinishReason, InferenceUsage? Usage,
    string? ResponseId, string? MessageId = null, string? Model = null);

public enum CapabilitySupport { Unknown, Supported, Unsupported }

public sealed record ModelDescriptor(
    string Provider, string Model, string? Profile, string Revision, CapabilitySupport Tools,
    CapabilitySupport Vision, CapabilitySupport StructuredOutput, long? ContextWindowTokens = null,
    long? MaximumOutputTokens = null, CapabilitySupport Temperature = CapabilitySupport.Unknown,
    CapabilitySupport TopP = CapabilitySupport.Unknown, IReadOnlyList<string>? AllowedReasoning = null);
