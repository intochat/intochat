using System.Text.Json.Serialization;
using IntoChat.OS.LocalSetup;
using IntoChat.OS.Release.Distribution;
using IntoChat.OS.Release.Hosting;

namespace IntoChat.OS.Release;

internal sealed record CompanionToolchainAssetEntry(
    string ToolId,
    string Version,
    string AssetFileName,
    string DownloadUrl,
    string ExpectedSha256,
    CompanionArchiveKind ArchiveKind,
    string[] ExtractedBinaryNames,
    string? TargetRelativePath = null);

internal sealed record CompanionToolchainManifestDocument(
    CompanionToolchainAssetEntry[] DevContainers,
    Dictionary<string, CompanionToolchainAssetEntry[]> ByRid);

internal sealed record TrustedSigningMetadata(
    [property: JsonPropertyName("Endpoint")] string Endpoint,
    [property: JsonPropertyName("CodeSigningAccountName")] string CodeSigningAccountName,
    [property: JsonPropertyName("CertificateProfileName")] string CertificateProfileName);

internal sealed record LatestReleaseAssetEntry(string Url, string Sha256);

internal sealed record LatestReleaseDocument(
    string Version,
    string Channel,
    Dictionary<string, LatestReleaseAssetEntry> Assets);

public sealed record SovereignOsSignedManifest(
    [property: JsonPropertyName("Version")] string Version,
    [property: JsonPropertyName("SecurityEpoch")] long SecurityEpoch,
    [property: JsonPropertyName("Architecture")] string Architecture,
    [property: JsonPropertyName("RootfsImageSha256")] string RootfsImageSha256,
    [property: JsonPropertyName("DmVerityRootHash")] string DmVerityRootHash,
    [property: JsonPropertyName("SignedUkiSha256")] string SignedUkiSha256,
    [property: JsonPropertyName("CompressedBytes")] long CompressedBytes,
    [property: JsonPropertyName("Ed25519Signature")] byte[] Ed25519Signature,
    [property: JsonPropertyName("DownloadUrl")] string? DownloadUrl = null);

internal sealed record SovereignOsCycloneDxDocument(
    [property: JsonPropertyName("bomFormat")] string BomFormat,
    [property: JsonPropertyName("specVersion")] string SpecVersion,
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("metadata")] SovereignOsCycloneDxMetadata Metadata,
    [property: JsonPropertyName("components")] SovereignOsCycloneDxComponent[] Components);

internal sealed record SovereignOsCycloneDxMetadata(
    [property: JsonPropertyName("component")] SovereignOsCycloneDxComponent Component);

internal sealed record SovereignOsCycloneDxComponent(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("description"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Description = null);

internal sealed record SovereignOsSlsaStatement(
    [property: JsonPropertyName("_type")] string Type,
    [property: JsonPropertyName("subject")] SovereignOsSlsaSubject[] Subject,
    [property: JsonPropertyName("predicateType")] string PredicateType,
    [property: JsonPropertyName("predicate")] SovereignOsSlsaPredicate Predicate);

internal sealed record SovereignOsSlsaSubject(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("digest")] SovereignOsSlsaDigest Digest);

internal sealed record SovereignOsSlsaDigest(
    [property: JsonPropertyName("sha256")] string Sha256,
    [property: JsonPropertyName("dmVerityRoot")] string DmVerityRoot);

internal sealed record SovereignOsSlsaPredicate(
    [property: JsonPropertyName("buildDefinition")] SovereignOsSlsaBuildDefinition BuildDefinition);

internal sealed record SovereignOsSlsaBuildDefinition(
    [property: JsonPropertyName("buildType")] string BuildType,
    [property: JsonPropertyName("externalParameters")] SovereignOsSlsaExternalParameters ExternalParameters);

internal sealed record SovereignOsSlsaExternalParameters(
    [property: JsonPropertyName("architecture")] string Architecture,
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("sourceDateEpoch")] long SourceDateEpoch);

internal sealed record DevicectlOutput(DevicectlResult? Result);
internal sealed record DevicectlResult(DevicectlDevice[]? Devices);
internal sealed record DevicectlDevice(DevicectlHardware? HardwareProperties, DevicectlDeviceProperties? DeviceProperties, DevicectlConnection? ConnectionProperties);
internal sealed record DevicectlHardware(string? Udid, string? Platform);
internal sealed record DevicectlDeviceProperties(string? Name);
internal sealed record DevicectlConnection(string? TransportType, string? PairingState);

internal sealed record SimctlOutput(Dictionary<string, SimctlSimulator[]>? Devices);
internal sealed record SimctlSimulator(string? State, string? Udid, string? Name);

internal sealed record NvidiaOpenManifest(NvidiaOpenPackage? NvidiaOpen);
internal sealed record NvidiaOpenPackage(string? Version);

internal sealed record FirmwareAllowlistDocument(
    int SchemaVersion,
    string? NvidiaOpenExpectedVersion,
    string[]? EarlyMicrocode,
    string[]? NvidiaGsp,
    string[]? WifiBluetooth,
    string[]? AmdIntelGpu);

internal sealed record OllamaTagsResponse(OllamaModelTag[]? Models);
internal sealed record OllamaModelTag(string? Name);
internal sealed record OllamaPullRequest(string Model, bool Stream);
internal sealed record OllamaPullLine(string? Error, string? Status, string? Digest, long? Total, long? Completed);

internal sealed record PreflightJsonResult(string Id, string Status, string Message, string? Fix);
internal sealed record PreflightJsonReport(int ExitCode, bool GpuDetected, PreflightJsonResult[] Results);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true, WriteIndented = true)]
[JsonSerializable(typeof(CompanionToolchainManifestDocument))]
[JsonSerializable(typeof(TrustedSigningMetadata))]
[JsonSerializable(typeof(LatestReleaseDocument))]
[JsonSerializable(typeof(SovereignOsSignedManifest))]
[JsonSerializable(typeof(SovereignUnbreakableVerificationReceipt))]
[JsonSerializable(typeof(SovereignOsCycloneDxDocument))]
[JsonSerializable(typeof(SovereignOsSlsaStatement))]
[JsonSerializable(typeof(DevicectlOutput))]
[JsonSerializable(typeof(SimctlOutput))]
[JsonSerializable(typeof(NvidiaOpenManifest))]
[JsonSerializable(typeof(FirmwareAllowlistDocument))]
[JsonSerializable(typeof(OllamaTagsResponse))]
[JsonSerializable(typeof(OllamaPullRequest))]
[JsonSerializable(typeof(OllamaPullLine))]
[JsonSerializable(typeof(PreflightJsonReport))]
[JsonSerializable(typeof(StagedKernelPointer))]
internal sealed partial class ReleaseJsonContext : JsonSerializerContext;
