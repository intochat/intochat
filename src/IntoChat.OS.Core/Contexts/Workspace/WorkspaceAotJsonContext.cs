using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Resonance;

namespace IntoChat.OS.Modules.Apps;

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
[JsonSerializable(typeof(Append))]
[JsonSerializable(typeof(LivePoint), TypeInfoPropertyName = "UiLivePoint")]
internal sealed partial class WorkspacePascalJsonContext : JsonSerializerContext;

internal sealed record ArtCraftCatalogItemWire(
    string Id,
    string Title,
    string Subtitle,
    string Category,
    string AccentHex,
    string Icon,
    string StaticWebPath,
    string? WebReleaseVersion,
    string? WebReleaseZipUrl,
    int DefaultWebPort,
    int DefaultMcpPort,
    string CliBinary,
    string DefaultDocument,
    string DefaultOutputDocument,
    string DefaultCommandId,
    string DefaultCommandTitle,
    string[] SupportedExtensions,
    string[] DefaultLayersOrTracks);

internal sealed record ArtCraftInstallResultWire(bool Installed, string AppId, string Path);

[JsonSourceGenerationOptions(
    JsonSerializerDefaults.Web,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(FocusJson))]
[JsonSerializable(typeof(FocusActionJson))]
[JsonSerializable(typeof(GiTurnReceipt))]
[JsonSerializable(typeof(GiTurnReceipt[]))]
[JsonSerializable(typeof(DecisionOutcomeResult))]
[JsonSerializable(typeof(ArtCraftCatalogItemWire))]
[JsonSerializable(typeof(ArtCraftCatalogItemWire[]))]
[JsonSerializable(typeof(ArtCraftInstallResultWire))]
[JsonSerializable(typeof(IntoChat.OS.Modules.Apps.Spaces.SpaceSnapshotDto))]
[JsonSerializable(typeof(IntoChat.OS.Modules.Apps.Spaces.SpaceSummaryDto[]))]
[JsonSerializable(typeof(IntoChat.OS.Modules.Apps.Spaces.RichEmbedDto[]))]
[JsonSerializable(typeof(IntoChat.CiRunners.CiRunnerPoolSnapshot))]
[JsonSerializable(typeof(IntoChat.OS.Modules.Infrastructure.Cloud.IntoChatCloudSnapshot))]
internal sealed partial class WorkspaceFocusJsonContext : JsonSerializerContext;

[JsonSourceGenerationOptions(
    JsonSerializerDefaults.Web,
    WriteIndented = true)]
[JsonSerializable(typeof(PortableBrainSnapshot))]
internal sealed partial class PortableBrainJsonContext : JsonSerializerContext;

[JsonSourceGenerationOptions]
[JsonSerializable(typeof(ExperienceStoreState))]
internal sealed partial class ExperienceStoreStateJsonContext : JsonSerializerContext;

internal sealed record SkillInstallPayload(
    [property: System.Text.Json.Serialization.JsonPropertyName("source")] string Source,
    [property: System.Text.Json.Serialization.JsonPropertyName("featureText")] string FeatureText);

[JsonSourceGenerationOptions]
[JsonSerializable(typeof(SkillInstallPayload))]
internal sealed partial class SkillInstallPayloadJsonContext : JsonSerializerContext;
