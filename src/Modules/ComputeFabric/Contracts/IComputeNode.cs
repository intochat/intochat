using System.ComponentModel;
using System.Text.Json.Serialization;
using DigitalBrain;
using IntoChat.OS;
using IntoChat.OS.Contracts;

namespace IntoChat.ComputeFabric;

[JsonConverter(typeof(JsonStringEnumConverter<ComputePriority>))]
public enum ComputePriority
{
    OwnerInteractiveVoice = 0,
    OwnerBackground = 1,
    PersonalPairCluster = 2,
    ExternalMeshGrant = 3,
}

[JsonConverter(typeof(JsonStringEnumConverter<ComputeBackendKind>))]
public enum ComputeBackendKind
{
    JailedLocalGpu = 0,
    NvidiaPairCluster = 1,
    SovereignMeshPeer = 2,
    CloudEnclave = 3,
}

public sealed record GpuSharePolicy(
    bool AllowPersonalPairCluster,
    bool AllowMeshFriendLending,
    int MinBatteryPercentOnUnplugged = 40,
    int MaxGpuTemperatureCelsius = 83,
    long ReservedOwnerVramBytes = 2L * 1024 * 1024 * 1024,
    bool PauseDuringOwnerVoiceCall = true);

public sealed record ThermalBatterySnapshot(
    string GpuName,
    long TotalVramBytes,
    long UsedVramBytes,
    int TemperatureCelsius,
    double PowerDrawWatts,
    bool IsSleepingD3Cold,
    bool OnAcPower,
    int? BatteryPercent,
    bool IsDischarging);

public sealed record PairedPersonalGpuNode(
    string NodeId,
    string ClusterLabel,
    string WireGuardEndpoint,
    DateTimeOffset PairedAtUtc,
    string[] AdvertisedModels);

public sealed record NvidiaPairPinTicket(
    string TicketId,
    string ClusterLabel,
    string SixDigitPin,
    DateTimeOffset ExpiresAtUtc,
    int MaxFailedAttempts = 3);

public sealed record ComputeFabricSnapshot(
    GpuSharePolicy SharePolicy,
    ThermalBatterySnapshot Telemetry,
    PairedPersonalGpuNode[] PairNodes,
    bool OwnerVoiceCallActive,
    bool ExternalLendingAdmitted,
    string? LendingPauseReason,
    long TotalLendedTokens,
    VerifiedEnclaveAttestationReceipt? LastVerifiedEnclaveReceipt = null);

[Signal("compute-fabric.policy-updated")]
public sealed record ComputeSharePolicyUpdated(GpuSharePolicy Policy) : Signal;

[Signal("compute-fabric.pair-node-added")]
public sealed record NvidiaPairNodeAdded(string NodeId, string ClusterLabel, string WireGuardEndpoint) : Signal;

[Signal("compute-fabric.pair-node-removed")]
public sealed record NvidiaPairNodeRemoved(string NodeId) : Signal;

[Signal("compute-fabric.tokens-lended")]
public sealed record ComputeTokensLended(long TokensAdded, long TotalLendedTokens) : Signal;

[NeuronAlias("compute-fabric"), DefaultNeuronType(ModuleId), DefaultNeuronKey(DefaultKey)]
[Description("Unified GPU compute fabric: live RTX/Vulkan/NPU telemetry, owner voice-call priority preemption, NVIDIA PAIR personal cluster pairing, and opt-in Sovereign Mesh GPU lending.")]
public interface IComputeNode
{
    const string ModuleId = "compute-fabric";
    const string DefaultKey = "node";

    [ReadOnlyCall, Interleaves]
    Task<ComputeFabricSnapshot> Read();

    Task<ComputeFabricSnapshot> UpdateSharePolicy(GpuSharePolicy policy);

    Task<NvidiaPairPinTicket> StartNvidiaPairPinPairing(string clusterLabel);

    Task<ComputeFabricSnapshot> CompleteNvidiaPairPinPairing(string peerEndpoint, string sixDigitPin, string[]? advertisedModels = null);

    Task<ComputeFabricSnapshot> RemovePairedNode(string nodeId);

    Task RecordLendedTokens(long tokens);
}
