using System.Text.Json.Serialization;
using IntoChat.Release.Hosting;

namespace IntoChat.Release;

internal sealed record TrustedSigningMetadata(
    [property: JsonPropertyName("Endpoint")] string Endpoint,
    [property: JsonPropertyName("CodeSigningAccountName")] string CodeSigningAccountName,
    [property: JsonPropertyName("CertificateProfileName")] string CertificateProfileName);

internal sealed record LatestReleaseAssetEntry(string Url, string Sha256);

internal sealed record LatestReleaseDocument(
    string Version,
    string Channel,
    Dictionary<string, LatestReleaseAssetEntry> Assets);

internal sealed record DevicectlOutput(DevicectlResult? Result);
internal sealed record DevicectlResult(DevicectlDevice[]? Devices);
internal sealed record DevicectlDevice(DevicectlHardware? HardwareProperties, DevicectlDeviceProperties? DeviceProperties, DevicectlConnection? ConnectionProperties);
internal sealed record DevicectlHardware(string? Udid, string? Platform);
internal sealed record DevicectlDeviceProperties(string? Name);
internal sealed record DevicectlConnection(string? TransportType, string? PairingState);

internal sealed record SimctlOutput(Dictionary<string, SimctlSimulator[]>? Devices);
internal sealed record SimctlSimulator(string? State, string? Udid, string? Name);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true, WriteIndented = true)]
[JsonSerializable(typeof(TrustedSigningMetadata))]
[JsonSerializable(typeof(LatestReleaseDocument))]
[JsonSerializable(typeof(DevicectlOutput))]
[JsonSerializable(typeof(SimctlOutput))]
[JsonSerializable(typeof(StagedKernelPointer))]
internal sealed partial class ReleaseJsonContext : JsonSerializerContext;
