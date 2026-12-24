using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using IntoChat.Modules.Mcp;
using IntoChat.Modules.Passenger;
using IntoChat.Modules.Tools;

namespace IntoChat.Modules.Plugins;

internal sealed record McpSeedPayloadWire(
    [property: JsonPropertyName("url")] string? Url,
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("header")] string? Header,
    [property: JsonPropertyName("prefix")] string? Prefix,
    [property: JsonPropertyName("token")] string Token,
    [property: JsonPropertyName("allowedTools")] string[]? AllowedTools,
    [property: JsonPropertyName("confirmationMode")] string ConfirmationMode);

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(string?[]))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(JsonElement[]))]
[JsonSerializable(typeof(JsonNode))]
[JsonSerializable(typeof(JsonObject))]
[JsonSerializable(typeof(JsonArray))]
[JsonSerializable(typeof(RemoteMcpPayload))]
[JsonSerializable(typeof(McpSeedPayloadWire))]
internal sealed partial class PluginsPascalJsonContext : JsonSerializerContext;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(Dictionary<string, object?>))]
[JsonSerializable(typeof(PassengerSession))]
[JsonSerializable(typeof(PassengerIdeState))]
[JsonSerializable(typeof(ToolDescriptor))]
[JsonSerializable(typeof(ToolDescriptor[]))]
[JsonSerializable(typeof(IReadOnlyList<ToolDescriptor>))]
[JsonSerializable(typeof(ToolResult))]
[JsonSerializable(typeof(ToolBlob))]
[JsonSerializable(typeof(ToolBlob[]))]
internal sealed partial class PluginsWebJsonContext : JsonSerializerContext;
