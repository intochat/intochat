using System.Text.Json.Serialization;

namespace IntoChat.ComputeFabric.Domain.Backends;

internal sealed record OpenAiChatMsg(string Role, string Content);

internal sealed record OpenAiChatReq(
    string Model,
    OpenAiChatMsg[] Messages,
    [property: JsonPropertyName("max_tokens")] int? MaxTokens = null,
    float? Temperature = null,
    bool Stream = false);

internal sealed record OpenAiChatChoiceDelta(string? Content);

internal sealed record OpenAiChatChoice(OpenAiChatMsg? Message, OpenAiChatChoiceDelta? Delta);

internal sealed record OpenAiChatUsage(
    [property: JsonPropertyName("prompt_tokens")] int PromptTokens,
    [property: JsonPropertyName("completion_tokens")] int CompletionTokens);

internal sealed record OpenAiChatResp(OpenAiChatChoice[]? Choices, OpenAiChatUsage? Usage);

internal sealed record OpenAiEmbedReq(string Model, string[] Input);

internal sealed record OpenAiEmbedData(float[] Embedding);

internal sealed record OpenAiEmbedResp(OpenAiEmbedData[]? Data, OpenAiChatUsage? Usage);

internal sealed record OpenAiModelItem(string Id);

internal sealed record OpenAiModelsListResp(OpenAiModelItem[]? Data);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(OpenAiChatReq))]
[JsonSerializable(typeof(OpenAiChatResp))]
[JsonSerializable(typeof(OpenAiEmbedReq))]
[JsonSerializable(typeof(OpenAiEmbedResp))]
[JsonSerializable(typeof(OpenAiModelsListResp))]
internal sealed partial class ComputeBackendOpenAiJsonContext : JsonSerializerContext;
