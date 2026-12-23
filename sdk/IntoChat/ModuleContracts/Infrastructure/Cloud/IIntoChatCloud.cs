using System.ComponentModel;
using System.Text.Json.Serialization;
using DigitalBrain;
using IntoChat.Contracts;

namespace IntoChat.Modules.Infrastructure.Cloud;

[JsonConverter(typeof(JsonStringEnumConverter<IntoChatCloudMode>))]
public enum IntoChatCloudMode
{
    PrivateMeshOnly = 0,
    ProvisionedCloud = 1,
    HybridMeshAndCloud = 2,
}

[JsonConverter(typeof(JsonStringEnumConverter<DeviceReplicaPolicy>))]
public enum DeviceReplicaPolicy
{
    FullReplica = 0,
    SmartLruCache = 1,
    OnDemandStream = 2,
}

[GenerateSerializer, Alias("cloud.vfs-backend-spec")]
public sealed record CloudStorageBackendSpec(
    [property: Id(0)] string BackendId,
    [property: Id(1)] string Kind,
    [property: Id(2)] string DisplayName,
    [property: Id(3)] bool ClientSideEncrypted,
    [property: Id(4)] long? QuotaBytes,
    [property: Id(5)] bool Connected,
    [property: Id(6), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EndpointOrShare = null);

[GenerateSerializer, Alias("cloud.vfs-snapshot")]
public sealed record IntoChatCloudSnapshot(
    [property: Id(0), JsonConverter(typeof(JsonStringEnumConverter<IntoChatCloudMode>))] IntoChatCloudMode Mode,
    [property: Id(1), JsonConverter(typeof(JsonStringEnumConverter<DeviceReplicaPolicy>))] DeviceReplicaPolicy ReplicaPolicy,
    [property: Id(2)] long LocalUsedBytes,
    [property: Id(3)] long LocalQuotaBytes,
    [property: Id(4)] int IndexedItemCount,
    [property: Id(5)] int PairedMeshDeviceCount,
    [property: Id(6)] CloudStorageBackendSpec[] Backends,
    [property: Id(7), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ProjectedLocalFolder = null,
    [property: Id(8)] DateTimeOffset? LastSyncedAtUtc = null);

[Signal("intochat-cloud.mode-changed")]
public sealed record IntoChatCloudModeChanged(IntoChatCloudMode Mode, DeviceReplicaPolicy Policy) : Signal;

[Signal("intochat-cloud.synced")]
public sealed record IntoChatCloudSynced(string BackendId, int SyncedItemCount, long TransferredBytes) : Signal;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
[Description("Dual-mode IntoChat Cloud Virtual Filesystem (IStorage + IStorageUpload) spanning private P2P Sovereign Mesh devices and optional Azure File Share, Azure Blob, or S3-compatible zero-knowledge cloud backends.")]
public interface IIntoChatCloud
{
    const string TypeName = "intochat-cloud";
    const string DefaultKey = "main";

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<IntoChatCloudSnapshot> Status(CancellationToken ct = default);

    Task<IntoChatCloudSnapshot> ConfigureMode(
        IntoChatCloudMode mode,
        DeviceReplicaPolicy replicaPolicy,
        long? cacheLimitBytes = null,
        CancellationToken ct = default);

    Task<IntoChatCloudSnapshot> UpsertBackend(CloudStorageBackendSpec backend, CancellationToken ct = default);

    Task<IntoChatCloudSnapshot> RemoveBackend(string backendId, CancellationToken ct = default);

    Task<int> SyncNow(string? backendId = null, CancellationToken ct = default);
}
