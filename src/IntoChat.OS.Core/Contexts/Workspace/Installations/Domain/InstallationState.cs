using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Modules.Apps.Installations;

[GenerateSerializer, Alias("installations.state")]
public sealed record InstallationState
{
    [Id(0)] public Installation[] Records { get; init; } = [];

    [Id(1)] public string[] Migrated { get; init; } = [];
}

[GenerateSerializer, Alias("installations.change")]
public sealed record InstallationChange(
    [property: Id(0)] CapabilityRef Id,
    [property: Id(1)] CapabilityKind Kind,
    [property: Id(2)] bool Enabled,
    [property: Id(3)] string? CasHash,
    [property: Id(4)] string? Version = null,
    [property: Id(5)] string? Digest = null);

[DigitalBrain.Signal("apps.installation-changed")]
public sealed record InstallationChanged(
    CapabilityRef Id,
    CapabilityKind Kind,
    bool Enabled,
    bool Installed,
    string? CasHash,
    string? Version = null) : DigitalBrain.Signal;

[DigitalBrain.Signal("apps.installation-faulted")]
public sealed record InstallationFaulted(
    CapabilityRef Id,
    CapabilityKind Kind,
    string Operation,
    string Reason) : DigitalBrain.Signal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true)]
[JsonSerializable(typeof(InstallationChanged))]
[JsonSerializable(typeof(InstallationFaulted))]
[JsonSerializable(typeof(CapabilityKind))]
[JsonSerializable(typeof(Installation))]
[JsonSerializable(typeof(Installation[]))]
public sealed partial class InstallationJsonContext : JsonSerializerContext;

public sealed record InstallationWriteResult(Installation? Previous, Installation Current, bool Changed);
