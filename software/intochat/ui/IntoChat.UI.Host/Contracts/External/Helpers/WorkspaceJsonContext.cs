using System.Text.Json.Serialization;
using IntoChat.Modules.Apps.Scripts;

namespace IntoChat.Modules.Apps;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false)]
[JsonSerializable(typeof(SoftwareScreenSpec))]
[JsonSerializable(typeof(DigestEnvelopeWire))]
[JsonSerializable(typeof(PortableBrainSnapshot))]
[JsonSerializable(typeof(BehaviorScriptManifest))]
[JsonSerializable(typeof(SoftwareAppPackage))]
internal sealed partial class WorkspaceJsonContext : JsonSerializerContext;
