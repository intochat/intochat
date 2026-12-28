using Orleans.Concurrency;

namespace IntoChat.Software.Mesh.Contracts;

[GenerateSerializer, Immutable, Alias("mesh.sync.snapshot")]
public sealed record MeshSyncSnapshot(
    [property: Id(0)] string PersonalMlsGroupId,
    [property: Id(1)] long MlsEpoch,
    [property: Id(2)] long LastPushedSequence,
    [property: Id(3)] long LastAppliedSequence,
    [property: Id(4)] int PendingOutboxCount,
    [property: Id(5)] DateTimeOffset LastSyncUtc);

[GenerateSerializer, Alias("mesh.sync.outbound-item")]
public sealed record MeshSyncOutboxItem(
    [property: Id(0)] long Sequence,
    [property: Id(1)] string StreamKey,
    [property: Id(2)] byte[] PlaintextDelta,
    [property: Id(3)] DateTimeOffset QueuedUtc);

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey("default")]
public interface IMeshSync : INeuron
{
    const string TypeName = "mesh.sync";
    const string WatchdogReminderName = "mesh-sync-watchdog";

    [ReadOnly]
    Task<MeshSyncSnapshot> GetStatusAsync(CancellationToken ct = default);

    Task<MeshSyncSnapshot> EnqueueDeltaAsync(string streamKey, byte[] plaintextDelta, CancellationToken ct = default);

    Task<MeshSyncSnapshot> TriggerReconcileAsync(string? deviceIdentity = null, CancellationToken ct = default);

    Task<MeshSyncOutboxItem[]> DrainOutboxAsync(int maxItems = 64, CancellationToken ct = default);

    Task ReportCheckpointAsync(long lastPushedSeq, long lastAppliedSeq, long mlsEpoch, int deltasApplied, CancellationToken ct = default);
}
