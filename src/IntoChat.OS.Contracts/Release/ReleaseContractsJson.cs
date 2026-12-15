using System.Text.Json.Serialization;

namespace IntoChat.OS.Contracts.Release;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(ReleaseManifest))]
[JsonSerializable(typeof(ReleaseManifestArtifacts))]
public sealed partial class ReleaseContractsJson : JsonSerializerContext;
