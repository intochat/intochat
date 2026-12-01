using System.Text.Json.Serialization;

namespace IntoChat.OS.Modules.Linear;

internal sealed record LinearMcpConnectPayload(
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("token")] string Token);

[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(LinearMcpConnectPayload))]
internal sealed partial class LinearJson : JsonSerializerContext;
