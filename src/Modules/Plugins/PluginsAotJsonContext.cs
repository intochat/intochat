using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.Google.Gmail;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.Modules.Passenger;
using IntoChat.OS.Modules.Salesforce;
using IntoChat.OS.Modules.Tools;
using IntoChat.OS.Modules.Web.Search;

namespace IntoChat.OS.Modules.Plugins;

internal sealed record GitHubInstallTokenWire(
    [property: JsonPropertyName("repository_ids")] long[] RepositoryIds,
    [property: JsonPropertyName("permissions")] Dictionary<string, string> Permissions);

internal sealed record GitHubAppJwtWire(
    [property: JsonPropertyName("iat")] long Iat,
    [property: JsonPropertyName("exp")] long Exp,
    [property: JsonPropertyName("iss")] string Iss);

internal sealed record GoogleDriveMetadataWire(
    [property: JsonPropertyName("name")] string? Name = null,
    [property: JsonPropertyName("mimeType")] string? MimeType = null,
    [property: JsonPropertyName("parents")] string[]? Parents = null,
    [property: JsonPropertyName("trashed")] bool? Trashed = null);

internal sealed record GmailPageContinuationWire(
    string ProviderToken,
    string Connection,
    string Mailbox,
    long Generation);

internal sealed record GmailWatchWireRequest(
    [property: JsonPropertyName("topicName")] string TopicName,
    [property: JsonPropertyName("labelIds")] string[] LabelIds,
    [property: JsonPropertyName("labelFilterBehavior")] string LabelFilterBehavior);

internal sealed record GmailCreateDraftWireRequest(
    [property: JsonPropertyName("message")] GmailRawMessageWire Message);

internal sealed record GmailRawMessageWire(
    [property: JsonPropertyName("raw")] string Raw);

internal sealed record McpSeedPayloadWire(
    [property: JsonPropertyName("url")] string? Url,
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("header")] string? Header,
    [property: JsonPropertyName("prefix")] string? Prefix,
    [property: JsonPropertyName("token")] string Token,
    [property: JsonPropertyName("allowedTools")] string[]? AllowedTools,
    [property: JsonPropertyName("confirmationMode")] string ConfirmationMode);

internal sealed record SalesforceUntrustedDataWire(
    [property: JsonPropertyName("data")] JsonElement Data);

internal sealed record SalesforceTextWire(
    [property: JsonPropertyName("text")] string Text);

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
[JsonSerializable(typeof(GoogleDriveMetadataWire))]
[JsonSerializable(typeof(GmailDraftRequest))]
[JsonSerializable(typeof(GmailPageContinuationWire))]
[JsonSerializable(typeof(GmailWatchWireRequest))]
[JsonSerializable(typeof(GmailCreateDraftWireRequest))]
[JsonSerializable(typeof(RemoteMcpPayload))]
[JsonSerializable(typeof(McpSeedPayloadWire))]
[JsonSerializable(typeof(SalesforceUntrustedDataWire))]
[JsonSerializable(typeof(SalesforceTextWire))]
internal sealed partial class PluginsPascalJsonContext : JsonSerializerContext;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(GmailWatchPush))]
[JsonSerializable(typeof(GmailPubSubPush))]
[JsonSerializable(typeof(GmailPubSubMessage))]
[JsonSerializable(typeof(SoqlQuery))]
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

[JsonSourceGenerationOptions(
    JsonSerializerDefaults.Web,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    PropertyNameCaseInsensitive = false)]
[JsonSerializable(typeof(GmailInboxRequest))]
[JsonSerializable(typeof(GmailInboxResult))]
[JsonSerializable(typeof(GmailDraftRequest))]
[JsonSerializable(typeof(GmailDraftPreviewResult))]
[JsonSerializable(typeof(GmailCreateDraftRequest))]
[JsonSerializable(typeof(GmailDraftCreationResult))]
[JsonSerializable(typeof(GmailDraftOperationRequest))]
[JsonSerializable(typeof(GmailDraftOperationResult))]
[JsonSerializable(typeof(GmailFailure))]
internal sealed partial class GmailStrictToolJsonContext : JsonSerializerContext;
