using IntoChat.Software.Mesh.Contracts;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Mesh.Runtime.Mesh.Sync;

[GenerateSerializer, Alias("mesh.sync.state")]
internal sealed class MeshSyncState
{
    [Id(0)] public string PersonalMlsGroupId { get; set; } = string.Empty;
    [Id(1)] public long MlsEpoch { get; set; }
    [Id(2)] public long LastPushedSequence { get; set; }
    [Id(3)] public long LastAppliedSequence { get; set; }
    [Id(4)] public long OutboxSequence { get; set; }
    [Id(5)] public List<MeshSyncOutboxItem> Outbox { get; set; } = [];
    [Id(6)] public DateTimeOffset LastSyncUtc { get; set; }
}

/// <summary>
/// Bounded (&lt;10 ms) Orleans control-plane grain for multi-device personal OpenMLS sync.
/// Delegates all cryptographic sealing, mailbox I/O, and QUIC replication to
/// <see cref="MeshSyncWorker"/> via <see cref="MeshSyncQueue"/> and registers an
/// <see cref="IRemindable"/> watchdog for automatic crash recovery.
/// </summary>
[GrainType(IMeshSync.TypeName)]
internal sealed class MeshSync(
    [PersistentState("mesh-sync", "brain-state")] IPersistentState<MeshSyncState> state,
    MeshSyncQueue queue)
    : Neuron<MeshSyncState>(state), IMeshSync, IRemindable
{
    private const int MaxOutboxItems = 256;

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(State.PersonalMlsGroupId))
        {
            State.PersonalMlsGroupId = $"personal-mesh:{Id.Brain.Value}";
            await Store(State);
        }

        try
        {
            _ = await this.RegisterOrUpdateReminder(
                IMeshSync.WatchdogReminderName,
                dueTime: TimeSpan.FromMinutes(1),
                period: TimeSpan.FromMinutes(1),
                cancellationToken);
        }
        catch (Exception ex) when (ex is OrleansException or InvalidOperationException or NotSupportedException)
        {
            // Lightweight InMemory test hosts without reminder table.
        }

        if (State.Outbox.Count > 0)
        {
            queue.TryEnqueue(new MeshSyncWorkItem(Id.Brain.Value, Id.Key, null));
        }
    }

    public Task<MeshSyncSnapshot> GetStatusAsync(CancellationToken ct = default)
        => Task.FromResult(ToSnapshot());

    public async Task<MeshSyncSnapshot> EnqueueDeltaAsync(string streamKey, byte[] plaintextDelta, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(streamKey);
        ArgumentNullException.ThrowIfNull(plaintextDelta);

        State.OutboxSequence++;
        State.Outbox.Add(new MeshSyncOutboxItem(State.OutboxSequence, streamKey.Trim(), plaintextDelta, Clock.GetUtcNow()));
        if (State.Outbox.Count > MaxOutboxItems)
        {
            State.Outbox.RemoveRange(0, State.Outbox.Count - MaxOutboxItems);
        }

        await Store(State);
        queue.TryEnqueue(new MeshSyncWorkItem(Id.Brain.Value, Id.Key, null));
        return ToSnapshot();
    }

    public Task<MeshSyncSnapshot> TriggerReconcileAsync(string? deviceIdentity = null, CancellationToken ct = default)
    {
        queue.TryEnqueue(new MeshSyncWorkItem(Id.Brain.Value, Id.Key, deviceIdentity));
        return Task.FromResult(ToSnapshot());
    }

    public async Task<MeshSyncOutboxItem[]> DrainOutboxAsync(int maxItems = 64, CancellationToken ct = default)
    {
        if (State.Outbox.Count == 0)
        {
            return [];
        }

        var take = Math.Min(Math.Max(1, maxItems), State.Outbox.Count);
        var batch = State.Outbox.GetRange(0, take).ToArray();
        State.Outbox.RemoveRange(0, take);
        await Store(State);
        return batch;
    }

    public async Task ReportCheckpointAsync(long lastPushedSeq, long lastAppliedSeq, long mlsEpoch, int deltasApplied, CancellationToken ct = default)
    {
        _ = deltasApplied;
        State.LastPushedSequence = Math.Max(State.LastPushedSequence, lastPushedSeq);
        State.LastAppliedSequence = Math.Max(State.LastAppliedSequence, lastAppliedSeq);
        State.MlsEpoch = Math.Max(State.MlsEpoch, mlsEpoch);
        State.LastSyncUtc = Clock.GetUtcNow();
        await Store(State);
    }

    public Task ReceiveReminder(string reminderName, TickStatus status)
    {
        queue.TryEnqueue(new MeshSyncWorkItem(Id.Brain.Value, Id.Key, null));
        return Task.CompletedTask;
    }

    private MeshSyncSnapshot ToSnapshot()
        => new(
            State.PersonalMlsGroupId,
            State.MlsEpoch,
            State.LastPushedSequence,
            State.LastAppliedSequence,
            State.Outbox.Count,
            State.LastSyncUtc);
}
