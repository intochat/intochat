using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using IntoChat.Modules.ArtCraft;
using IntoChat.Modules.Mcp;
using IntoChat.Modules.Passenger;
using IntoChat.Modules.Tools;
using IntoChat.Modules.Web.Search;

namespace IntoChat.Modules.Plugins;

internal sealed record GitHubInstallTokenWire(
    [property: JsonPropertyName("repository_ids")] long[] RepositoryIds,
    [property: JsonPropertyName("permissions")] Dictionary<string, string> Permissions);

internal sealed record GitHubAppJwtWire(
    [property: JsonPropertyName("iat")] long Iat,
    [property: JsonPropertyName("exp")] long Exp,
    [property: JsonPropertyName("iss")] string Iss);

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
[JsonSerializable(typeof(FigCraftTokensExport))]
[JsonSerializable(typeof(FigCraftExportSummary))]
[JsonSerializable(typeof(GitHubInstallTokenWire))]
[JsonSerializable(typeof(GitHubAppJwtWire))]
[JsonSerializable(typeof(RemoteMcpPayload))]
[JsonSerializable(typeof(McpSeedPayloadWire))]
internal sealed partial class PluginsPascalJsonContext : JsonSerializerContext;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(Dictionary<string, object?>))]
[JsonSerializable(typeof(SearxngResponse))]
[JsonSerializable(typeof(BraveResponse))]
[JsonSerializable(typeof(TavilyRequest))]
[JsonSerializable(typeof(TavilyResponse))]
[JsonSerializable(typeof(WikipediaSearchResponse))]
[JsonSerializable(typeof(PassengerSession))]
[JsonSerializable(typeof(PassengerIdeState))]
[JsonSerializable(typeof(ToolDescriptor))]
[JsonSerializable(typeof(ToolDescriptor[]))]
[JsonSerializable(typeof(IReadOnlyList<ToolDescriptor>))]
[JsonSerializable(typeof(ToolResult))]
[JsonSerializable(typeof(ToolBlob))]
[JsonSerializable(typeof(ToolBlob[]))]
internal sealed partial class PluginsWebJsonContext : JsonSerializerContext;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    PropertyNameCaseInsensitive = true)]
internal sealed partial class PluginsCamelJsonContext : JsonSerializerContext;

