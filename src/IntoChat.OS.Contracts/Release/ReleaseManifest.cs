using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Contracts.Release;

public sealed record ReleaseManifest(
    string Version,
    string OsImage,
    string SandboxImage,
    string DevBoxImage,
    string? Commit = null,
    string? DevSlotImage = null,
    string? Channel = null,
    string? ProducedAt = null,
    string? ContractSurfaceHash = null,
    ReleaseManifestArtifacts? Artifacts = null)
{
    public string ToJson() => JsonSerializer.Serialize(this, ReleaseContractsJson.Default.ReleaseManifest);

    public static ReleaseManifest? FromJson(string json)
        => JsonSerializer.Deserialize(json, ReleaseContractsJson.Default.ReleaseManifest);
}

public sealed record ReleaseManifestArtifacts(
    string? Digest = null,
    long? ByteSize = null,
    IReadOnlyList<string>? Images = null,
    IReadOnlyList<string>? Packages = null);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(ReleaseManifest))]
[JsonSerializable(typeof(ReleaseManifestArtifacts))]
public sealed partial class ReleaseContractsJson : JsonSerializerContext;
