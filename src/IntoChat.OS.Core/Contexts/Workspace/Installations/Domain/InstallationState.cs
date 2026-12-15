using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Modules.Apps.Installations;

/// <summary>Persisted shape of the one per-brain installation ledger.</summary>
[GenerateSerializer, Alias("installations.state")]
public sealed record InstallationState
{
    [Id(0)] public Installation[] Records { get; init; } = [];

    /// <summary>
    /// Legacy source keys whose records were folded into this ledger (for example "experience:acct-alice/my-exp" or
    /// "skill:swe/qa-release"). Each legacy record is imported at most once and left in place as a rollback copy.
    /// </summary>
    [Id(1)] public string[] Migrated { get; init; } = [];
}

/// <summary>A ledger mutation: install, update, enable/disable or uninstall one capability.</summary>
[GenerateSerializer, Alias("installations.change")]
public sealed record InstallationChange(
    [property: Id(0)] CapabilityRef Id,
    [property: Id(1)] CapabilityKind Kind,
    [property: Id(2)] bool Enabled,
    [property: Id(3)] string? CasHash,
    [property: Id(4)] string? Version = null,
    [property: Id(5)] string? Digest = null);

/// <summary>
/// Published by the installation ledger whenever a capability is installed, updated, enabled, disabled or uninstalled in a
/// brain. Runtime activation is a projection of this fact: behavior scripts, Mind observation/inhibition, screens and
/// installed-app tiles follow the ledger instead of branching inside an installer.
/// </summary>
[DigitalBrain.Signal("apps.installation-changed")]
public sealed record InstallationChanged(
    CapabilityRef Id,
    CapabilityKind Kind,
    bool Enabled,
    bool Installed,
    string? CasHash,
    string? Version = null) : DigitalBrain.Signal;

/// <summary>Published when an activation projection refused or failed to apply an installation change.</summary>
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

/// <summary>What the ledger holds for one capability on write: the record and the previous one, if any.</summary>
public sealed record InstallationWriteResult(Installation? Previous, Installation Current, bool Changed);
