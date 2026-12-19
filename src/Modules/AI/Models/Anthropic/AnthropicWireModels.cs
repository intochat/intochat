using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Modules.AI.Models.Anthropic;

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(AnthropicMessagesRequest))]
[JsonSerializable(typeof(AnthropicMessageWire))]
[JsonSerializable(typeof(AnthropicContentBlockWire))]
[JsonSerializable(typeof(AnthropicImageSourceWire))]
[JsonSerializable(typeof(AnthropicToolWire))]
[JsonSerializable(typeof(AnthropicMessagesResponse))]
[JsonSerializable(typeof(AnthropicStreamEventWire))]
[JsonSerializable(typeof(AnthropicUsageWire))]
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(JsonObject))]
internal sealed partial class AnthropicWireJsonContext : JsonSerializerContext;

internal sealed record AnthropicMessagesRequest(
    [property: JsonPropertyName("model")] string Model,
    [property: JsonPropertyName("max_tokens")] int MaxTokens,
    [property: JsonPropertyName("messages")] AnthropicMessageWire[] Messages,
    [property: JsonPropertyName("system")] string? System = null,
    [property: JsonPropertyName("temperature")] float? Temperature = null,
    [property: JsonPropertyName("top_p")] float? TopP = null,
    [property: JsonPropertyName("top_k")] int? TopK = null,
    [property: JsonPropertyName("stop_sequences")] string[]? StopSequences = null,
    [property: JsonPropertyName("tools")] AnthropicToolWire[]? Tools = null,
    [property: JsonPropertyName("stream")] bool? Stream = null);

internal sealed record AnthropicMessageWire(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("content")] AnthropicContentBlockWire[] Content);

internal sealed record AnthropicContentBlockWire(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("text")] string? Text = null,
    [property: JsonPropertyName("id")] string? Id = null,
    [property: JsonPropertyName("name")] string? Name = null,
    [property: JsonPropertyName("input")] JsonElement? Input = null,
    [property: JsonPropertyName("tool_use_id")] string? ToolUseId = null,
    [property: JsonPropertyName("content")] string? ToolResultContent = null,
    [property: JsonPropertyName("is_error")] bool? IsError = null,
    [property: JsonPropertyName("source")] AnthropicImageSourceWire? Source = null);

internal sealed record AnthropicImageSourceWire(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("media_type")] string MediaType,
    [property: JsonPropertyName("data")] string Data);

internal sealed record AnthropicToolWire(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("type")] string? Type = null,
    [property: JsonPropertyName("description")] string? Description = null,
    [property: JsonPropertyName("input_schema")] JsonElement? InputSchema = null);

internal sealed record AnthropicMessagesResponse(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("type")] string? Type,
    [property: JsonPropertyName("role")] string? Role,
    [property: JsonPropertyName("model")] string? Model,
    [property: JsonPropertyName("content")] AnthropicContentBlockWire[]? Content,
    [property: JsonPropertyName("stop_reason")] string? StopReason,
    [property: JsonPropertyName("usage")] AnthropicUsageWire? Usage);

internal sealed record AnthropicUsageWire(
    [property: JsonPropertyName("input_tokens")] long? InputTokens,
    [property: JsonPropertyName("output_tokens")] long? OutputTokens);

internal sealed record AnthropicStreamEventWire(
    [property: JsonPropertyName("type")] string? Type,
    [property: JsonPropertyName("index")] int? Index,
    [property: JsonPropertyName("message")] AnthropicMessagesResponse? Message,
    [property: JsonPropertyName("content_block")] AnthropicContentBlockWire? ContentBlock,
    [property: JsonPropertyName("delta")] AnthropicStreamDeltaWire? Delta,
    [property: JsonPropertyName("usage")] AnthropicUsageWire? Usage);

internal sealed record AnthropicStreamDeltaWire(
    [property: JsonPropertyName("type")] string? Type,
    [property: JsonPropertyName("text")] string? Text,
    [property: JsonPropertyName("partial_json")] string? PartialJson,
    [property: JsonPropertyName("stop_reason")] string? StopReason);
