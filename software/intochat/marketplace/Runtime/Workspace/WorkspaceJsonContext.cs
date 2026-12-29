using System.Text.Json.Serialization;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Packages;
using IntoChat.Sdk.Secrets;
using IntoChat.Software.Marketplace.Runtime.Workspace.Apps;

namespace IntoChat.Software.Marketplace.Runtime.Workspace;

[JsonSourceGenerationOptions(
    JsonSerializerDefaults.Web,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    MaxDepth = 128)]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(IReadOnlyList<string>))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(SoftwareAppPackage))]
[JsonSerializable(typeof(SoftwareScreenSpec))]
[JsonSerializable(typeof(AppInstallRequest))]
[JsonSerializable(typeof(AppPackage))]
[JsonSerializable(typeof(SandboxDispatchResult))]
[JsonSerializable(typeof(DigestFileWire))]
[JsonSerializable(typeof(DigestEnvelopeWire))]
[JsonSerializable(typeof(SkillInstallPayload))]
[JsonSerializable(typeof(SealedSecret))]
[JsonSerializable(typeof(AppSnapshot))]
[JsonSerializable(typeof(AppState))]
[JsonSerializable(typeof(AppPublication))]
[JsonSerializable(typeof(AppOrigin))]
[JsonSerializable(typeof(AppInstallReceipt))]
internal sealed partial class WorkspaceJsonContext : JsonSerializerContext;

internal sealed record SkillInstallPayload(string Source, string Feature);
