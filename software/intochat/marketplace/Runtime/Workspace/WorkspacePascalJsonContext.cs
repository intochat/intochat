using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using System.Text.Json.Serialization;

namespace IntoChat.Software.Marketplace.Runtime.Workspace;

internal sealed record StudioDocumentUpdatedWire(
    [property: JsonPropertyName("brain")] string Brain,
    [property: JsonPropertyName("studioId")] string StudioId,
    [property: JsonPropertyName("documentPath")] string DocumentPath,
    [property: JsonPropertyName("revision")] string Revision,
    [property: JsonPropertyName("updatedAt")] DateTimeOffset UpdatedAt);

internal sealed record ArtCraftRouteTargetWire(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("title")] string Title);

internal sealed record FlutterJsonRpcWire(
    [property: JsonPropertyName("jsonrpc")] string JsonRpc,
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("method")] string Method,
    [property: JsonPropertyName("params"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FlutterJsonRpcParamsWire? Params = null);

internal sealed record FlutterJsonRpcParamsWire(
    [property: JsonPropertyName("isolateId")] string IsolateId,
    [property: JsonPropertyName("objectGroup"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ObjectGroup = null);

[JsonSourceGenerationOptions]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(IReadOnlyList<string>))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(Dictionary<string, ArtCraftRouteTargetWire>))]
[JsonSerializable(typeof(StudioDocumentUpdatedWire))]
[JsonSerializable(typeof(FlutterJsonRpcWire))]
[JsonSerializable(typeof(LivePoint), TypeInfoPropertyName = "UiLivePoint")]
internal sealed partial class WorkspacePascalJsonContext : JsonSerializerContext;
