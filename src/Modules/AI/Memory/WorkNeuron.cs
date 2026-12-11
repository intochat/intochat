using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans;
using Orleans;
using Orleans.Journaling;
using Orleans.Runtime;
using Orleans.Streams;

namespace IntoChat.OS.Modules.AI.Memory;

[GenerateSerializer, Alias("ai.work.metadata")]
internal sealed record WorkMetadata(
    [property: Id(0)] string WorkId,
    [property: Id(1)] string Owner,
    [property: Id(2)] string Key,
    [property: Id(3)] string Title,
    [property: Id(4)] string ConversationKey,
    [property: Id(5)] int Total,
    [property: Id(6)] DateTimeOffset StartedAt);

/// <summary>
/// Pure DDD state machine transitions for <see cref="IWork"/> items, shared identically between
/// Orleans <see cref="WorkItemGrain"/> (<see cref="DurableGrain"/>) and <c>TestOS</c> in-memory execution.
/// </summary>
internal static class WorkDomain
{
    public static (WorkMetadata Meta, WorkPhaseState Phase, WorkEvent.Started? Started, string? LogLine) Begin(
        string workId,
        WorkMetadata? existingMeta,
        WorkPhaseState? existingPhase,
        string owner,
        string key,
        string title,
        int total,
        string conversationKey,
        DateTimeOffset now)
    {
        if (existingMeta is not null && existingPhase is WorkPhaseState.RunningPhase or WorkPhaseState.BlockedPhase)
        {
            return (existingMeta, existingPhase, null, null);
        }

        var clampedTotal = Math.Max(0, total);
        var meta = new WorkMetadata(workId, owner.Trim(), key.Trim(), title, conversationKey.Trim(), clampedTotal, now);
        var running = new WorkPhaseState.RunningPhase("Starting", 0, clampedTotal, 0);
        var started = new WorkEvent.Started(workId, meta.Owner, meta.ConversationKey, now, title, clampedTotal);
        return (meta, running, started, $"[{now:O}] Started: {title}");
    }

    public static (WorkPhaseState.RunningPhase Phase, WorkEvent.Progressed Event, string LogLine) Advance(
        WorkMetadata meta,
        WorkPhaseState? currentPhase,
        int done,
        long cursor,
        DateTimeOffset now)
    {
        if (currentPhase is not WorkPhaseState.RunningPhase current)
        {
            throw new InvalidOperationException($"Work '{meta.WorkId}' is not running.");
        }

        var clampedDone = Math.Max(0, Math.Min(done, meta.Total));
        var next = new WorkPhaseState.RunningPhase(current.ActiveStep, clampedDone, meta.Total, cursor);
        var evt = new WorkEvent.Progressed(meta.WorkId, meta.Owner, meta.ConversationKey, now, current.ActiveStep, clampedDone, meta.Total, cursor);
        return (next, evt, $"[{now:O}] Progress {clampedDone}/{meta.Total} (cursor={cursor})");
    }

    public static (WorkPhaseState.BlockedPhase Phase, WorkEvent.Blocked Event, string LogLine) Block(
        WorkMetadata meta,
        WorkPhaseState? currentPhase,
        WorkBlockReason reason,
        long resumeCursor,
        DateTimeOffset now)
    {
        var done = currentPhase switch
        {
            WorkPhaseState.RunningPhase r => r.Done,
            WorkPhaseState.BlockedPhase b => b.Done,
            _ => 0,
        };
        var blocked = new WorkPhaseState.BlockedPhase(reason, now, done, meta.Total, resumeCursor);
        var evt = new WorkEvent.Blocked(meta.WorkId, meta.Owner, meta.ConversationKey, now, reason);
        return (blocked, evt, $"[{now:O}] Blocked: {reason.SummaryText}");
    }

    public static (WorkPhaseState.RunningPhase Phase, WorkEvent.Unblocked Event, string LogLine) Unblock(
        WorkMetadata meta,
        WorkPhaseState? currentPhase,
        string? resolutionPayload,
        DateTimeOffset now)
    {
        if (currentPhase is not WorkPhaseState.BlockedPhase blocked)
        {
            throw new InvalidOperationException($"Work '{meta.WorkId}' is not blocked.");
        }

        var resolution = resolutionPayload ?? string.Empty;
        var running = new WorkPhaseState.RunningPhase("Resumed", blocked.Done, meta.Total, blocked.ResumeCursor);
        var evt = new WorkEvent.Unblocked(meta.WorkId, meta.Owner, meta.ConversationKey, now, resolution);
        return (running, evt, $"[{now:O}] Unblocked");
    }

    public static (WorkPhaseState.CompletedPhase Phase, WorkEvent.Finished? Event, string? LogLine) Complete(
        WorkMetadata meta,
        WorkPhaseState? currentPhase,
        DateTimeOffset now)
    {
        if (currentPhase is WorkPhaseState.CompletedPhase already)
        {
            return (already, null, null);
        }
        if (currentPhase is not WorkPhaseState.RunningPhase)
        {
            throw new InvalidOperationException($"Work '{meta.WorkId}' is not running.");
        }

        var completed = new WorkPhaseState.CompletedPhase(meta.Title, now);
        var evt = new WorkEvent.Finished(meta.WorkId, meta.Owner, meta.ConversationKey, now, completed);
        return (completed, evt, $"[{now:O}] Completed");
    }

    public static (WorkPhaseState.FailedPhase Phase, WorkEvent.Finished? Event, string? LogLine) Fail(
        WorkMetadata meta,
        WorkPhaseState? currentPhase,
        string? error,
        DateTimeOffset now)
    {
        if (currentPhase is WorkPhaseState.FailedPhase already)
        {
            return (already, null, null);
        }

        var cursor = currentPhase switch
        {
            WorkPhaseState.RunningPhase r => r.Cursor,
            WorkPhaseState.BlockedPhase b => b.ResumeCursor,
            _ => 0L,
        };
        var message = error ?? "Work failed.";
        var failed = new WorkPhaseState.FailedPhase(message, Retryable: true, cursor, now);
        var evt = new WorkEvent.Finished(meta.WorkId, meta.Owner, meta.ConversationKey, now, failed);
        return (failed, evt, $"[{now:O}] Failed: {message}");
    }

    public static (WorkPhaseState Phase, WorkEvent.Finished? Event, string? LogLine) Cancel(
        WorkMetadata meta,
        WorkPhaseState? currentPhase,
        string? cancelledBy,
        string? reason,
        DateTimeOffset now)
    {
        if (currentPhase is WorkPhaseState.CancelledPhase or WorkPhaseState.CompletedPhase or WorkPhaseState.FailedPhase)
        {
            return (currentPhase, null, null);
        }

        var actor = string.IsNullOrWhiteSpace(cancelledBy) ? "user" : cancelledBy.Trim();
        var detail = string.IsNullOrWhiteSpace(reason) ? actor : $"{actor} ({reason.Trim()})";
        var cancelled = new WorkPhaseState.CancelledPhase(detail, now);
        var evt = new WorkEvent.Finished(meta.WorkId, meta.Owner, meta.ConversationKey, now, cancelled);
        return (cancelled, evt, $"[{now:O}] Cancelled: {detail}");
    }

    public static (WorkMetadata Meta, WorkPhaseState Phase) Rehydrate(WorkSnapshot snapshot)
    {
        var meta = new WorkMetadata(
            snapshot.WorkId,
            snapshot.Owner,
            snapshot.Key,
            snapshot.Title,
            snapshot.ConversationKey,
            snapshot.Total,
            snapshot.StartedAt);

        var phase = snapshot.State ?? snapshot.Phase switch
        {
            "running" => new WorkPhaseState.RunningPhase("Running", snapshot.Done, snapshot.Total, snapshot.Cursor),
            "completed" => new WorkPhaseState.CompletedPhase(snapshot.Title, snapshot.FinishedAt ?? snapshot.StartedAt),
            "failed" => new WorkPhaseState.FailedPhase(snapshot.Error ?? "Work failed.", true, snapshot.Cursor, snapshot.FinishedAt ?? snapshot.StartedAt),
            "cancelled" => new WorkPhaseState.CancelledPhase(snapshot.Error ?? "user", snapshot.FinishedAt ?? snapshot.StartedAt),
            _ => new WorkPhaseState.QueuedPhase(snapshot.StartedAt),
        };

        return (meta, phase);
    }

    public static WorkSnapshot ToSnapshot(WorkMetadata meta, WorkPhaseState phase) => phase switch
    {
        WorkPhaseState.QueuedPhase q => new(meta.WorkId, meta.Owner, meta.Key, meta.Title, meta.ConversationKey, phase.PhaseName, 0, meta.Total, 0, null, q.QueuedAt, null, phase, null),
        WorkPhaseState.RunningPhase r => new(meta.WorkId, meta.Owner, meta.Key, meta.Title, meta.ConversationKey, phase.PhaseName, r.Done, meta.Total, r.Cursor, null, meta.StartedAt, null, phase, null),
        WorkPhaseState.BlockedPhase b => new(meta.WorkId, meta.Owner, meta.Key, meta.Title, meta.ConversationKey, phase.PhaseName, b.Done, meta.Total, b.ResumeCursor, null, meta.StartedAt, null, phase, b.Reason.SummaryText),
        WorkPhaseState.CompletedPhase c => new(meta.WorkId, meta.Owner, meta.Key, meta.Title, meta.ConversationKey, phase.PhaseName, meta.Total, meta.Total, 0, null, meta.StartedAt, c.CompletedAt, phase, null),
        WorkPhaseState.FailedPhase f => new(meta.WorkId, meta.Owner, meta.Key, meta.Title, meta.ConversationKey, phase.PhaseName, 0, meta.Total, f.LastCursor, f.Error, meta.StartedAt, f.FailedAt, phase, null),
        WorkPhaseState.CancelledPhase x => new(meta.WorkId, meta.Owner, meta.Key, meta.Title, meta.ConversationKey, phase.PhaseName, 0, meta.Total, 0, $"Cancelled by {x.CancelledBy}", meta.StartedAt, x.CancelledAt, phase, null),
        _ => throw new InvalidOperationException($"Unhandled WorkPhaseState '{phase.GetType().Name}'."),
    };
}

[Alias("ai.work.item-grain")]
internal interface IWorkItemGrain : IGrainWithStringKey
{
    Task<byte[]> BeginAsync(string owner, string key, string title, int total, string conversationKey, CancellationToken ct = default);
    Task<byte[]> AdvanceAsync(int done, long cursor, CancellationToken ct = default);
    Task<byte[]> BlockAsync(byte[] reasonJson, long resumeCursor, CancellationToken ct = default);
    Task<byte[]> UnblockAsync(string resolutionPayload, CancellationToken ct = default);
    Task PublishEventAsync(byte[] eventJson, CancellationToken ct = default);
    Task<byte[]> CompleteAsync(CancellationToken ct = default);
    Task<byte[]> FailAsync(string error, CancellationToken ct = default);
    Task<byte[]> CancelAsync(string cancelledBy, string? reason, CancellationToken ct = default);
    Task<byte[]?> InspectAsync(CancellationToken ct = default);
}

/// <summary>
/// Per-work-item Orleans 10.4.2 <see cref="DurableGrain"/> persisting O(1) JSONL delta mutations (Volatile locally,
/// Azure Append Blobs on Azurite/Cloud) and synchronizing collaborating agents &amp; skills via <c>Orleans.Streams</c>.
/// </summary>
[GrainType("ai.work.item")]
internal sealed class WorkItemGrain : DurableGrain, IWorkItemGrain
{
    private readonly IDurableValue<WorkMetadata?> _meta;
    private readonly IDurableValue<byte[]?> _phaseJson;
    private readonly IDurableList<string> _log;
    private readonly IDurableDictionary<string, string> _artifacts;
    private readonly TimeProvider _clock;

    public WorkItemGrain(IDurableStateManager stateManager, TimeProvider? clock = null)
    {
        _meta = stateManager.GetOrAddValue<WorkMetadata?>("meta");
        _phaseJson = stateManager.GetOrAddValue<byte[]?>("phase");
        _log = stateManager.GetOrAddList<string>("log");
        _artifacts = stateManager.GetOrAddDictionary<string, string>("artifacts");
        _clock = clock ?? TimeProvider.System;
    }

    private WorkPhaseState? CurrentPhase => _phaseJson.Value is { Length: > 0 } b
        ? (WorkPhaseState?)RuntimeProtocol.Deserialize(b, typeof(WorkPhaseState))
        : null;

    private void SetPhase(WorkPhaseState state)
        => _phaseJson.Value = RuntimeProtocol.SerializeToUtf8Bytes(state, typeof(WorkPhaseState));

    internal static byte[] EncodeSnapshot(WorkSnapshot s)
        => RuntimeProtocol.SerializeToUtf8Bytes(s, typeof(WorkSnapshot));

    internal static WorkSnapshot DecodeSnapshot(byte[] b)
        => (WorkSnapshot)RuntimeProtocol.Deserialize(b, typeof(WorkSnapshot))!;

    private (string BrainId, string WorkId) SplitKey()
    {
        var raw = this.GetPrimaryKeyString();
        var slash = raw.IndexOf('/', StringComparison.Ordinal);
        return slash > 0 ? (raw[..slash], raw[(slash + 1)..]) : ("owner", raw);
    }

    public async Task<byte[]> BeginAsync(
        string owner,
        string key,
        string title,
        int total,
        string conversationKey,
        CancellationToken ct = default)
    {
        var (_, workId) = SplitKey();
        var (meta, phase, started, logLine) = WorkDomain.Begin(
            workId, _meta.Value, CurrentPhase, owner, key, title, total, conversationKey, _clock.GetUtcNow());

        if (started is not null)
        {
            _meta.Value = meta;
            SetPhase(phase);
            if (logLine is not null) { _log.Add(logLine); }
            await WriteStateAsync(ct);
            await EmitStreamAsync(started);
        }

        return EncodeSnapshot(WorkDomain.ToSnapshot(meta, phase));
    }

    public async Task<byte[]> AdvanceAsync(int done, long cursor, CancellationToken ct = default)
    {
        var meta = RequireMeta();
        var (next, evt, logLine) = WorkDomain.Advance(meta, CurrentPhase, done, cursor, _clock.GetUtcNow());
        SetPhase(next);
        _log.Add(logLine);
        await WriteStateAsync(ct);
        await EmitStreamAsync(evt);
        return EncodeSnapshot(WorkDomain.ToSnapshot(meta, next));
    }

    public async Task<byte[]> BlockAsync(byte[] reasonJson, long resumeCursor, CancellationToken ct = default)
    {
        var reason = (WorkBlockReason?)RuntimeProtocol.Deserialize(reasonJson, typeof(WorkBlockReason))
            ?? throw new ArgumentNullException(nameof(reasonJson));
        var meta = RequireMeta();
        var (blocked, evt, logLine) = WorkDomain.Block(meta, CurrentPhase, reason, resumeCursor, _clock.GetUtcNow());
        SetPhase(blocked);
        _log.Add(logLine);
        await WriteStateAsync(ct);
        await EmitStreamAsync(evt);
        return EncodeSnapshot(WorkDomain.ToSnapshot(meta, blocked));
    }

    public async Task<byte[]> UnblockAsync(string resolutionPayload, CancellationToken ct = default)
    {
        var meta = RequireMeta();
        var (running, evt, logLine) = WorkDomain.Unblock(meta, CurrentPhase, resolutionPayload, _clock.GetUtcNow());
        _artifacts["last_unblock_resolution"] = evt.ResolutionPayload;
        SetPhase(running);
        _log.Add(logLine);
        await WriteStateAsync(ct);
        await EmitStreamAsync(evt);
        return EncodeSnapshot(WorkDomain.ToSnapshot(meta, running));
    }

    public async Task PublishEventAsync(byte[] eventJson, CancellationToken ct = default)
    {
        var evt = (WorkEvent?)RuntimeProtocol.Deserialize(eventJson, typeof(WorkEvent))
            ?? throw new ArgumentNullException(nameof(eventJson));
        var now = _clock.GetUtcNow();
        if (evt is WorkEvent.ArtifactProduced art)
        {
            _artifacts[art.Key] = art.UriOrValue;
        }
        _log.Add($"[{now:O}] Event {evt.GetType().Name} from {evt.SourceId}");
        await WriteStateAsync(ct);
        await EmitStreamAsync(evt);
    }

    public async Task<byte[]> CompleteAsync(CancellationToken ct = default)
    {
        var meta = RequireMeta();
        var (completed, evt, logLine) = WorkDomain.Complete(meta, CurrentPhase, _clock.GetUtcNow());
        if (evt is not null)
        {
            SetPhase(completed);
            if (logLine is not null) { _log.Add(logLine); }
            await WriteStateAsync(ct);
            await EmitStreamAsync(evt);
        }
        return EncodeSnapshot(WorkDomain.ToSnapshot(meta, completed));
    }

    public async Task<byte[]> FailAsync(string error, CancellationToken ct = default)
    {
        var meta = RequireMeta();
        var (failed, evt, logLine) = WorkDomain.Fail(meta, CurrentPhase, error, _clock.GetUtcNow());
        if (evt is not null)
        {
            SetPhase(failed);
            if (logLine is not null) { _log.Add(logLine); }
            await WriteStateAsync(ct);
            await EmitStreamAsync(evt);
        }
        return EncodeSnapshot(WorkDomain.ToSnapshot(meta, failed));
    }

    public async Task<byte[]> CancelAsync(string cancelledBy, string? reason, CancellationToken ct = default)
    {
        var meta = RequireMeta();
        var (cancelled, evt, logLine) = WorkDomain.Cancel(meta, CurrentPhase, cancelledBy, reason, _clock.GetUtcNow());
        if (evt is not null)
        {
            SetPhase(cancelled);
            if (logLine is not null) { _log.Add(logLine); }
            await WriteStateAsync(ct);
            await EmitStreamAsync(evt);
        }
        return EncodeSnapshot(WorkDomain.ToSnapshot(meta, cancelled));
    }

    public Task<byte[]?> InspectAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(_meta.Value is { } m && CurrentPhase is { } p ? EncodeSnapshot(WorkDomain.ToSnapshot(m, p)) : null);
    }

    private WorkMetadata RequireMeta()
        => _meta.Value ?? throw new InvalidOperationException("Work item has not been started.");

    private async Task EmitStreamAsync(WorkEvent evt)
    {
        try
        {
            var (brainId, workId) = SplitKey();
            var streams = this.GetStreamProvider(BrainStorageHosting.StreamProviderName);
            var payload = RuntimeProtocol.SerializeToUtf8Bytes(evt, typeof(WorkEvent));
            await streams.GetStream<byte[]>(StreamId.Create("work", $"{brainId}/{workId}")).OnNextAsync(payload);
            if (evt is WorkEvent.CodeChanged)
            {
                await streams.GetStream<byte[]>(StreamId.Create("brain.code", brainId)).OnNextAsync(payload);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Trace.TraceWarning($"WorkItemGrain stream emit skipped: {ex.Message}");
        }
    }
}

internal sealed record WorkIndexState
{
    public WorkSnapshot[] Runs { get; init; } = [];
}

/// <summary>
/// Brain-scoped coordinator neuron (<c>ai.work</c>) routing each <c>WorkId</c> to its dedicated <see cref="WorkItemGrain"/>
/// (<see cref="DurableGrain"/> + <c>Orleans.Streams</c>) on a silo while maintaining the recent-work index and emitting
/// <see cref="WorkChanged"/> / <see cref="WorkEvent"/> signals for UI and <c>TestOS</c> subscribers.
/// </summary>
[Neuron("ai.work")]
internal sealed class WorkNeuron : Neuron<WorkIndexState>, IWork
{
    private readonly IGrainFactory? grains;

    static WorkNeuron()
    {
        RuntimeProtocol.Register(WorkJsonContext.Default);
    }

    public WorkNeuron(IGrainFactory? grains = null) => this.grains = grains;

    public async Task<WorkSnapshot> Begin(
        string owner,
        string key,
        string title,
        int total,
        string conversationKey,
        CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationKey);

        var workId = IdOf(owner, key);
        var now = Context.Time.GetUtcNow();
        WorkSnapshot snapshot;

        if (grains is not null)
        {
            var existingInIndex = State.Runs.FirstOrDefault(r => string.Equals(r.WorkId, workId, StringComparison.Ordinal));
            snapshot = WorkItemGrain.DecodeSnapshot(await ItemGrain(workId).BeginAsync(owner, key, title, total, conversationKey, ct).ConfigureAwait(true));
            if (existingInIndex is { Phase: "running" or "blocked" } && snapshot.StartedAt == existingInIndex.StartedAt)
            {
                await Publish(Changed(snapshot)).ConfigureAwait(true);
                return snapshot;
            }
        }
        else
        {
            var existing = State.Runs.FirstOrDefault(r => string.Equals(r.WorkId, workId, StringComparison.Ordinal));
            var (existingMeta, existingPhase) = existing is not null ? WorkDomain.Rehydrate(existing) : (null, null);
            var (meta, phase, started, _) = WorkDomain.Begin(workId, existingMeta, existingPhase, owner, key, title, total, conversationKey, now);
            snapshot = WorkDomain.ToSnapshot(meta, phase);
            if (started is null)
            {
                await Publish(Changed(snapshot)).ConfigureAwait(true);
                return snapshot;
            }
        }

        await RecordAndPublishAsync(snapshot, new WorkEvent.Started(workId, snapshot.Owner, snapshot.ConversationKey, now, snapshot.Title, snapshot.Total)).ConfigureAwait(true);
        return snapshot;
    }

    public async Task Advance(string workId, int done, long cursor, CancellationToken ct = default)
    {
        RequireSameBrain();
        var now = Context.Time.GetUtcNow();
        WorkSnapshot snapshot;

        if (grains is not null)
        {
            snapshot = WorkItemGrain.DecodeSnapshot(await ItemGrain(workId).AdvanceAsync(done, cursor, ct).ConfigureAwait(true));
        }
        else
        {
            var (meta, currentPhase) = WorkDomain.Rehydrate(FindLocal(workId));
            var (next, _, _) = WorkDomain.Advance(meta, currentPhase, done, cursor, now);
            snapshot = WorkDomain.ToSnapshot(meta, next);
        }

        await RecordAndPublishAsync(snapshot, new WorkEvent.Progressed(snapshot.WorkId, snapshot.Owner, snapshot.ConversationKey, now, snapshot.Title, snapshot.Done, snapshot.Total, snapshot.Cursor)).ConfigureAwait(true);
    }

    public async Task<WorkSnapshot> Block(string workId, WorkBlockReason reason, long resumeCursor = 0, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentNullException.ThrowIfNull(reason);
        var now = Context.Time.GetUtcNow();
        WorkSnapshot snapshot;

        if (grains is not null)
        {
            var reasonJson = RuntimeProtocol.SerializeToUtf8Bytes(reason, typeof(WorkBlockReason));
            snapshot = WorkItemGrain.DecodeSnapshot(await ItemGrain(workId).BlockAsync(reasonJson, resumeCursor, ct).ConfigureAwait(true));
        }
        else
        {
            var (meta, currentPhase) = WorkDomain.Rehydrate(FindLocal(workId));
            var (blocked, _, _) = WorkDomain.Block(meta, currentPhase, reason, resumeCursor, now);
            snapshot = WorkDomain.ToSnapshot(meta, blocked);
        }

        await RecordAndPublishAsync(snapshot, new WorkEvent.Blocked(snapshot.WorkId, snapshot.Owner, snapshot.ConversationKey, now, reason)).ConfigureAwait(true);
        return snapshot;
    }

    public async Task<WorkSnapshot> Unblock(string workId, string resolutionPayload, CancellationToken ct = default)
    {
        RequireSameBrain();
        var now = Context.Time.GetUtcNow();
        WorkSnapshot snapshot;

        if (grains is not null)
        {
            snapshot = WorkItemGrain.DecodeSnapshot(await ItemGrain(workId).UnblockAsync(resolutionPayload, ct).ConfigureAwait(true));
        }
        else
        {
            var (meta, currentPhase) = WorkDomain.Rehydrate(FindLocal(workId));
            var (running, _, _) = WorkDomain.Unblock(meta, currentPhase, resolutionPayload, now);
            snapshot = WorkDomain.ToSnapshot(meta, running);
        }

        await RecordAndPublishAsync(snapshot, new WorkEvent.Unblocked(snapshot.WorkId, snapshot.Owner, snapshot.ConversationKey, now, resolutionPayload ?? string.Empty)).ConfigureAwait(true);
        return snapshot;
    }

    public async Task PublishEvent(string workId, WorkEvent evt, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentNullException.ThrowIfNull(evt);
        if (grains is not null)
        {
            var eventJson = RuntimeProtocol.SerializeToUtf8Bytes(evt, typeof(WorkEvent));
            await ItemGrain(workId).PublishEventAsync(eventJson, ct).ConfigureAwait(true);
        }
        await Publish(evt).ConfigureAwait(true);
    }

    public async Task Complete(string workId, CancellationToken ct = default)
    {
        RequireSameBrain();
        var now = Context.Time.GetUtcNow();
        WorkSnapshot snapshot;

        if (grains is not null)
        {
            if (State.Runs.FirstOrDefault(r => string.Equals(r.WorkId, workId?.Trim(), StringComparison.Ordinal)) is { Phase: "completed" })
            {
                return;
            }
            snapshot = WorkItemGrain.DecodeSnapshot(await ItemGrain(workId!).CompleteAsync(ct).ConfigureAwait(true));
        }
        else
        {
            var (meta, currentPhase) = WorkDomain.Rehydrate(FindLocal(workId));
            var (completed, evt, _) = WorkDomain.Complete(meta, currentPhase, now);
            if (evt is null) { return; }
            snapshot = WorkDomain.ToSnapshot(meta, completed);
        }

        await RecordAndPublishAsync(snapshot, new WorkEvent.Finished(snapshot.WorkId, snapshot.Owner, snapshot.ConversationKey, now, snapshot.State!)).ConfigureAwait(true);
    }

    public async Task Fail(string workId, string error, CancellationToken ct = default)
    {
        RequireSameBrain();
        var now = Context.Time.GetUtcNow();
        WorkSnapshot snapshot;

        if (grains is not null)
        {
            if (State.Runs.FirstOrDefault(r => string.Equals(r.WorkId, workId?.Trim(), StringComparison.Ordinal)) is { Phase: "failed" })
            {
                return;
            }
            snapshot = WorkItemGrain.DecodeSnapshot(await ItemGrain(workId!).FailAsync(error, ct).ConfigureAwait(true));
        }
        else
        {
            var (meta, currentPhase) = WorkDomain.Rehydrate(FindLocal(workId));
            var (failed, evt, _) = WorkDomain.Fail(meta, currentPhase, error, now);
            if (evt is null) { return; }
            snapshot = WorkDomain.ToSnapshot(meta, failed);
        }

        await RecordAndPublishAsync(snapshot, new WorkEvent.Finished(snapshot.WorkId, snapshot.Owner, snapshot.ConversationKey, now, snapshot.State!)).ConfigureAwait(true);
    }

    public async Task<WorkSnapshot> Cancel(string workId, string? reason = null, CancellationToken ct = default)
    {
        var caller = RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(workId);
        var cleanWorkId = workId.Trim();
        var actor = caller.For?.Principal ?? caller.Actor.ToString();
        var now = Context.Time.GetUtcNow();
        WorkSnapshot snapshot;

        if (grains is not null)
        {
            if (State.Runs.FirstOrDefault(r => string.Equals(r.WorkId, cleanWorkId, StringComparison.Ordinal)) is { Phase: "completed" or "failed" or "cancelled" } terminal)
            {
                return terminal;
            }
            snapshot = WorkItemGrain.DecodeSnapshot(await ItemGrain(cleanWorkId).CancelAsync(actor, reason, ct).ConfigureAwait(true));
            if (snapshot.Phase is "completed" or "failed")
            {
                return snapshot;
            }
        }
        else
        {
            var (meta, currentPhase) = WorkDomain.Rehydrate(FindLocal(cleanWorkId));
            var (cancelled, evt, _) = WorkDomain.Cancel(meta, currentPhase, actor, reason, now);
            snapshot = WorkDomain.ToSnapshot(meta, cancelled);
            if (evt is null)
            {
                return snapshot;
            }
        }

        await RecordAndPublishAsync(snapshot, new WorkEvent.Finished(snapshot.WorkId, snapshot.Owner, snapshot.ConversationKey, now, snapshot.State!)).ConfigureAwait(true);
        return snapshot;
    }

    public async Task<WorkSnapshot?> Inspect(string workId, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(workId);
        if (grains is not null)
        {
            var raw = await ItemGrain(workId).InspectAsync(ct).ConfigureAwait(true);
            if (raw is not null) { return WorkItemGrain.DecodeSnapshot(raw); }
        }
        return State.Runs.FirstOrDefault(r => string.Equals(r.WorkId, workId.Trim(), StringComparison.Ordinal));
    }

    public Task<WorkSnapshot[]> List(CancellationToken ct = default)
    {
        RequireSameBrain();
        return Task.FromResult(State.Runs);
    }

    private IWorkItemGrain ItemGrain(string workId)
        => grains!.GetGrain<IWorkItemGrain>($"{Id.Brain.Value}/{workId.Trim()}");

    private WorkSnapshot FindLocal(string workId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workId);
        return State.Runs.FirstOrDefault(r => string.Equals(r.WorkId, workId.Trim(), StringComparison.Ordinal))
            ?? throw new ArgumentException($"Work '{workId}' was not found.", nameof(workId));
    }

    private async Task RecordAndPublishAsync(WorkSnapshot snapshot, WorkEvent evt)
    {
        var next = MergeRunCatalog(State.Runs, snapshot);
        await Save(State with { Runs = next }, [Changed(snapshot), evt]).ConfigureAwait(true);
    }

    internal static WorkSnapshot[] MergeRunCatalog(WorkSnapshot[] existing, WorkSnapshot updated)
    {
        const int MaxActiveRuns = 4_096;
        const int MaxTerminalRuns = 128;

        var others = existing.Where(r => !string.Equals(r.WorkId, updated.WorkId, StringComparison.Ordinal));
        var isUpdatedActive = updated.Phase is "running" or "blocked";

        var active = others
            .Where(static r => r.Phase is "running" or "blocked")
            .TakeLast(isUpdatedActive ? MaxActiveRuns - 1 : MaxActiveRuns)
            .ToList();
        var terminal = others
            .Where(static r => r.Phase is not ("running" or "blocked"))
            .TakeLast(isUpdatedActive ? MaxTerminalRuns : MaxTerminalRuns - 1)
            .ToList();

        if (isUpdatedActive) { active.Add(updated); }
        else { terminal.Add(updated); }

        return [.. terminal, .. active];
    }

    internal static string IdOf(string owner, string key)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{owner.Trim()}|{key.Trim()}")))[..24];

    private static WorkChanged Changed(WorkSnapshot work) => new(
        work.WorkId,
        work.Owner,
        work.Key,
        work.Title,
        work.ConversationKey,
        work.Phase,
        work.Done,
        work.Total,
        work.Error,
        work.BlockedPrompt);
}
