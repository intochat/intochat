using System.Text.Json;

namespace IntoChat.OS.Contracts.Release;

// The one release document exchanged between the OS release pipeline and the cloud release pipeline.
// Cloud reads release-manifest.json through jq for .version, .osImage, .sandboxImage and .devBoxImage and pins the
// pulled image coordinates from it; the JSON is camelCase (version, osImage, sandboxImage, devBoxImage, commit,
// devSlotImage, channel, producedAt, contractSurfaceHash, artifacts). Renaming a property is a wire break.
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

// Artifact facts emitted next to the manifest. Optional so a manifest written before the field existed still binds.
public sealed record ReleaseManifestArtifacts(
    string? Digest = null,
    long? ByteSize = null,
    IReadOnlyList<string>? Images = null,
    IReadOnlyList<string>? Packages = null);
