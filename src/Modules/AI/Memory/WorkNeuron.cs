using System.Security.Cryptography;
using System.Text;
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
    Task<byte[]?> InspectAsync(CancellationToken ct = default);
}

/// <summary>
/// Per-work-item Orleans 10.4.2 <see cref="DurableGrain"/> persisting O(1) JSONL delta mutations to Azure Append Blobs
/// (Azurite locally, Azure Storage in Cloud) and synchronizing collaborating agents &amp; skills via <c>Orleans.Streams</c>.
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
        ? (WorkPhaseState?)DigitalBrain.Invocation.RuntimeProtocol.Deserialize(b, typeof(WorkPhaseState))
        : null;

    private void SetPhase(WorkPhaseState state)
        => _phaseJson.Value = DigitalBrain.Invocation.RuntimeProtocol.SerializeToUtf8Bytes(state, typeof(WorkPhaseState));

    internal static byte[] EncodeSnapshot(WorkSnapshot s)
        => DigitalBrain.Invocation.RuntimeProtocol.SerializeToUtf8Bytes(s, typeof(WorkSnapshot));

    internal static WorkSnapshot DecodeSnapshot(byte[] b)
        => (WorkSnapshot)DigitalBrain.Invocation.RuntimeProtocol.Deserialize(b, typeof(WorkSnapshot))!;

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
        if (_meta.Value is not null && CurrentPhase is WorkPhaseState.RunningPhase or WorkPhaseState.BlockedPhase)
        {
            return EncodeSnapshot(ToSnapshot(_meta.Value, CurrentPhase));
        }

        var (_, workId) = SplitKey();
        var now = _clock.GetUtcNow();
        var clampedTotal = Math.Max(0, total);
        var meta = new WorkMetadata(workId, owner.Trim(), key.Trim(), title, conversationKey.Trim(), clampedTotal, now);
        var running = new WorkPhaseState.RunningPhase("Starting", 0, clampedTotal, 0);

        _meta.Value = meta;
        SetPhase(running);
        _log.Add($"[{now:O}] Started: {title}");
        await WriteStateAsync(ct);

        await EmitStreamAsync(new WorkEvent.Started(workId, meta.Owner, meta.ConversationKey, now, title, clampedTotal));
        return EncodeSnapshot(ToSnapshot(meta, running));
    }

    public async Task<byte[]> AdvanceAsync(int done, long cursor, CancellationToken ct = default)
    {
        var meta = RequireMeta();
        if (CurrentPhase is not WorkPhaseState.RunningPhase current)
        {
            throw new InvalidOperationException($"Work '{meta.WorkId}' is not running.");
        }

        var now = _clock.GetUtcNow();
        var clampedDone = Math.Max(0, Math.Min(done, meta.Total));
        var next = new WorkPhaseState.RunningPhase(current.ActiveStep, clampedDone, meta.Total, cursor);
        SetPhase(next);
        _log.Add($"[{now:O}] Progress {clampedDone}/{meta.Total} (cursor={cursor})");
        await WriteStateAsync(ct);

        await EmitStreamAsync(new WorkEvent.Progressed(meta.WorkId, meta.Owner, meta.ConversationKey, now, current.ActiveStep, clampedDone, meta.Total, cursor));
        return EncodeSnapshot(ToSnapshot(meta, next));
    }

    public async Task<byte[]> BlockAsync(byte[] reasonJson, long resumeCursor, CancellationToken ct = default)
    {
        var reason = (WorkBlockReason?)DigitalBrain.Invocation.RuntimeProtocol.Deserialize(reasonJson, typeof(WorkBlockReason))
            ?? throw new ArgumentNullException(nameof(reasonJson));
        var meta = RequireMeta();
        var now = _clock.GetUtcNow();
        var done = CurrentPhase switch
        {
            WorkPhaseState.RunningPhase r => r.Done,
            WorkPhaseState.BlockedPhase b => b.Done,
            _ => 0,
        };
        var blocked = new WorkPhaseState.BlockedPhase(reason, now, done, meta.Total, resumeCursor);
        SetPhase(blocked);
        _log.Add($"[{now:O}] Blocked: {reason.SummaryText}");
        await WriteStateAsync(ct);

        await EmitStreamAsync(new WorkEvent.Blocked(meta.WorkId, meta.Owner, meta.ConversationKey, now, reason));
        return EncodeSnapshot(ToSnapshot(meta, blocked));
    }

    public async Task<byte[]> UnblockAsync(string resolutionPayload, CancellationToken ct = default)
    {
        var meta = RequireMeta();
        if (CurrentPhase is not WorkPhaseState.BlockedPhase blocked)
        {
            throw new InvalidOperationException($"Work '{meta.WorkId}' is not blocked.");
        }

        var now = _clock.GetUtcNow();
        _artifacts["last_unblock_resolution"] = resolutionPayload ?? string.Empty;
        var running = new WorkPhaseState.RunningPhase("Resumed", blocked.Done, meta.Total, blocked.ResumeCursor);
        SetPhase(running);
        _log.Add($"[{now:O}] Unblocked");
        await WriteStateAsync(ct);

        await EmitStreamAsync(new WorkEvent.Unblocked(meta.WorkId, meta.Owner, meta.ConversationKey, now, resolutionPayload ?? string.Empty));
        return EncodeSnapshot(ToSnapshot(meta, running));
    }

    public async Task PublishEventAsync(byte[] eventJson, CancellationToken ct = default)
    {
        var evt = (WorkEvent?)DigitalBrain.Invocation.RuntimeProtocol.Deserialize(eventJson, typeof(WorkEvent))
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
        if (CurrentPhase is WorkPhaseState.CompletedPhase already)
        {
            return EncodeSnapshot(ToSnapshot(meta, already));
        }
        if (CurrentPhase is not WorkPhaseState.RunningPhase)
        {
            throw new InvalidOperationException($"Work '{meta.WorkId}' is not running.");
        }

        var now = _clock.GetUtcNow();
        var completed = new WorkPhaseState.CompletedPhase(meta.Title, now);
        SetPhase(completed);
        _log.Add($"[{now:O}] Completed");
        await WriteStateAsync(ct);

        await EmitStreamAsync(new WorkEvent.Finished(meta.WorkId, meta.Owner, meta.ConversationKey, now, completed));
        return EncodeSnapshot(ToSnapshot(meta, completed));
    }

    public async Task<byte[]> FailAsync(string error, CancellationToken ct = default)
    {
        var meta = RequireMeta();
        if (CurrentPhase is WorkPhaseState.FailedPhase already)
        {
            return EncodeSnapshot(ToSnapshot(meta, already));
        }

        var now = _clock.GetUtcNow();
        var cursor = CurrentPhase switch
        {
            WorkPhaseState.RunningPhase r => r.Cursor,
            WorkPhaseState.BlockedPhase b => b.ResumeCursor,
            _ => 0L,
        };
        var failed = new WorkPhaseState.FailedPhase(error ?? "Work failed.", Retryable: true, cursor, now);
        SetPhase(failed);
        _log.Add($"[{now:O}] Failed: {error}");
        await WriteStateAsync(ct);

        await EmitStreamAsync(new WorkEvent.Finished(meta.WorkId, meta.Owner, meta.ConversationKey, now, failed));
        return EncodeSnapshot(ToSnapshot(meta, failed));
    }

    public Task<byte[]?> InspectAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(_meta.Value is { } m && CurrentPhase is { } p ? EncodeSnapshot(ToSnapshot(m, p)) : null);
    }

    private WorkMetadata RequireMeta()
        => _meta.Value ?? throw new InvalidOperationException("Work item has not been started.");

    private async Task EmitStreamAsync(WorkEvent evt)
    {
        try
        {
            var (brainId, workId) = SplitKey();
            var streams = this.GetStreamProvider(BrainStorageHosting.StreamProviderName);
            var payload = DigitalBrain.Invocation.RuntimeProtocol.SerializeToUtf8Bytes(evt, typeof(WorkEvent));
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

    internal static WorkSnapshot ToSnapshot(WorkMetadata meta, WorkPhaseState phase) => phase switch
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
        DigitalBrain.Invocation.RuntimeProtocol.Register(WorkJsonContext.Default);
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
        WorkSnapshot snapshot;
        if (grains is not null)
        {
            snapshot = WorkItemGrain.DecodeSnapshot(await ItemGrain(workId).BeginAsync(owner, key, title, total, conversationKey, ct).ConfigureAwait(true));
        }
        else
        {
            var existing = State.Runs.FirstOrDefault(r => string.Equals(r.WorkId, workId, StringComparison.Ordinal));
            if (existing is { Phase: "running" or "blocked" })
            {
                await Publish(Changed(existing)).ConfigureAwait(true);
                return existing;
            }
            var now = Context.Time.GetUtcNow();
            var clampedTotal = Math.Max(0, total);
            var running = new WorkPhaseState.RunningPhase("Starting", 0, clampedTotal, 0);
            snapshot = WorkItemGrain.ToSnapshot(new WorkMetadata(workId, owner.Trim(), key.Trim(), title, conversationKey.Trim(), clampedTotal, now), running);
        }

        await RecordAndPublishAsync(snapshot, new WorkEvent.Started(workId, snapshot.Owner, snapshot.ConversationKey, Context.Time.GetUtcNow(), snapshot.Title, snapshot.Total)).ConfigureAwait(true);
        return snapshot;
    }

    public async Task Advance(string workId, int done, long cursor, CancellationToken ct = default)
    {
        RequireSameBrain();
        WorkSnapshot snapshot;
        if (grains is not null)
        {
            snapshot = WorkItemGrain.DecodeSnapshot(await ItemGrain(workId).AdvanceAsync(done, cursor, ct).ConfigureAwait(true));
        }
        else
        {
            var current = FindLocal(workId);
            if (current.Phase != "running") { throw new InvalidOperationException($"Work '{workId}' is not running."); }
            var clamped = Math.Max(0, Math.Min(done, current.Total));
            var phase = new WorkPhaseState.RunningPhase("Running", clamped, current.Total, cursor);
            snapshot = current with { Done = clamped, Cursor = cursor, State = phase };
        }

        await RecordAndPublishAsync(snapshot, new WorkEvent.Progressed(snapshot.WorkId, snapshot.Owner, snapshot.ConversationKey, Context.Time.GetUtcNow(), snapshot.Title, snapshot.Done, snapshot.Total, snapshot.Cursor)).ConfigureAwait(true);
    }

    public async Task<WorkSnapshot> Block(string workId, WorkBlockReason reason, long resumeCursor = 0, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentNullException.ThrowIfNull(reason);
        var now = Context.Time.GetUtcNow();
        WorkSnapshot snapshot;
        if (grains is not null)
        {
            var reasonJson = DigitalBrain.Invocation.RuntimeProtocol.SerializeToUtf8Bytes(reason, typeof(WorkBlockReason));
            snapshot = WorkItemGrain.DecodeSnapshot(await ItemGrain(workId).BlockAsync(reasonJson, resumeCursor, ct).ConfigureAwait(true));
        }
        else
        {
            var current = FindLocal(workId);
            var blocked = new WorkPhaseState.BlockedPhase(reason, now, current.Done, current.Total, resumeCursor);
            snapshot = current with { Phase = "blocked", Cursor = resumeCursor, State = blocked, BlockedPrompt = reason.SummaryText };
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
            var current = FindLocal(workId);
            if (current.Phase != "blocked") { throw new InvalidOperationException($"Work '{workId}' is not blocked."); }
            var running = new WorkPhaseState.RunningPhase("Resumed", current.Done, current.Total, current.Cursor);
            snapshot = current with { Phase = "running", State = running, BlockedPrompt = null };
        }

        await RecordAndPublishAsync(snapshot, new WorkEvent.Unblocked(snapshot.WorkId, snapshot.Owner, snapshot.ConversationKey, now, resolutionPayload)).ConfigureAwait(true);
        return snapshot;
    }

    public async Task PublishEvent(string workId, WorkEvent evt, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentNullException.ThrowIfNull(evt);
        if (grains is not null)
        {
            var eventJson = DigitalBrain.Invocation.RuntimeProtocol.SerializeToUtf8Bytes(evt, typeof(WorkEvent));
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
            snapshot = WorkItemGrain.DecodeSnapshot(await ItemGrain(workId).CompleteAsync(ct).ConfigureAwait(true));
        }
        else
        {
            var current = FindLocal(workId);
            if (current.Phase == "completed") { return; }
            if (current.Phase != "running") { throw new InvalidOperationException($"Work '{workId}' is not running."); }
            var completed = new WorkPhaseState.CompletedPhase(current.Title, now);
            snapshot = current with { Phase = "completed", Done = current.Total, Error = null, FinishedAt = now, State = completed, BlockedPrompt = null };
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
            snapshot = WorkItemGrain.DecodeSnapshot(await ItemGrain(workId).FailAsync(error, ct).ConfigureAwait(true));
        }
        else
        {
            var current = FindLocal(workId);
            if (current.Phase == "failed") { return; }
            var failed = new WorkPhaseState.FailedPhase(error, Retryable: true, current.Cursor, now);
            snapshot = current with { Phase = "failed", Error = error, FinishedAt = now, State = failed, BlockedPrompt = null };
        }

        await RecordAndPublishAsync(snapshot, new WorkEvent.Finished(snapshot.WorkId, snapshot.Owner, snapshot.ConversationKey, now, snapshot.State!)).ConfigureAwait(true);
    }

    public async Task<WorkSnapshot?> Inspect(string workId, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(workId);
        if (grains is not null)
        {
            var raw = await ItemGrain(workId).InspectAsync(ct).ConfigureAwait(true);
            return raw is null ? null : WorkItemGrain.DecodeSnapshot(raw);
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
        WorkSnapshot[] next = [.. State.Runs.Where(r => !string.Equals(r.WorkId, snapshot.WorkId, StringComparison.Ordinal)).TakeLast(63), snapshot];
        await Save(State with { Runs = next }, [Changed(snapshot), evt]).ConfigureAwait(true);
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
