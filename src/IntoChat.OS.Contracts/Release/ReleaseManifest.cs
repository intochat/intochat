namespace IntoChat.OS.Contracts.Release;

// The release manifest is the one document the OS release pipeline exchanges with the cloud release pipeline
// (cloud .github/workflows/release.yml reads .version, .osImage, .sandboxImage and .devBoxImage through jq
// from release-manifest.json and pins the pulled image coordinates from it). The property names are the JSON
// names: the analyzer emits camelCase (version, osImage, sandboxImage, devBoxImage); renaming one is a wire break.
public sealed record ReleaseManifest(
    string Version,
    string OsImage,
    string SandboxImage,
    string DevBoxImage,
    string? Channel = null,
    string? ProducedAt = null,
    string? ContractSurfaceHash = null,
    ReleaseManifestArtifacts? Artifacts = null);

// Artifact facts emitted next to the manifest. Optional so a manifest written before the field existed still binds.
public sealed record ReleaseManifestArtifacts(
    string? Digest = null,
    long? ByteSize = null,
    IReadOnlyList<string>? Images = null,
    IReadOnlyList<string>? Packages = null);
