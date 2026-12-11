using System.Diagnostics;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using Orleans;
using Orleans.Journaling;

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
/// Pure immutable DDD entity representing one work run and its closed <see cref="WorkPhaseState"/> discriminated union.
/// Zero Orleans, zero <c>byte[]</c> marshaling, zero stringly-typed phase comparisons.
/// </summary>
internal sealed record WorkRun(
    WorkId Id,
    string Owner,
    string Key,
    string Title,
    string ConversationKey,
    int Total,
    DateTimeOffset StartedAt,
    WorkPhaseState Phase)
{
    public static WorkRun FromSnapshot(WorkSnapshot snapshot) => new(
        new WorkId(snapshot.WorkId),
        snapshot.Owner,
        snapshot.Key,
        snapshot.Title,
        snapshot.ConversationKey,
        snapshot.Total,
        snapshot.StartedAt,
        snapshot.TypedPhase);

    public static (WorkRun Run, WorkEvent.Started? Event) Begin(
        WorkRun? existing,
        string owner,
        string key,
        string title,
        int total,
        string conversationKey,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationKey);

        if (existing is { Phase.IsActive: true })
        {
            return (existing, null);
        }

        var id = WorkId.From(owner, key);
        var clampedTotal = Math.Max(0, total);
        var cleanOwner = owner.Trim();
        var cleanKey = key.Trim();
        var cleanConv = conversationKey.Trim();
        var running = new WorkPhaseState.RunningPhase("Starting", 0, clampedTotal, 0);
        var run = new WorkRun(id, cleanOwner, cleanKey, title, cleanConv, clampedTotal, now, running);
        return (run, new WorkEvent.Started(id, cleanOwner, cleanConv, now, title, clampedTotal));
    }

    public (WorkRun Next, WorkEvent.Progressed Event) Advance(int done, long cursor, DateTimeOffset now) => Phase switch
    {
        WorkPhaseState.RunningPhase current => Transition(
            current with { Done = Math.Clamp(done, 0, Total), Cursor = cursor },
            new WorkEvent.Progressed(Id, Owner, ConversationKey, now, current.ActiveStep, Math.Clamp(done, 0, Total), Total, cursor)),
        _ => throw new InvalidOperationException($"Work '{Id}' is not running (current phase: '{Phase.PhaseName}')."),
    };

    public (WorkRun Next, WorkEvent.Blocked Event) Block(WorkBlockReason reason, long resumeCursor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(reason);
        var blocked = new WorkPhaseState.BlockedPhase(reason, now, Phase.EffectiveDone(Total), Total, resumeCursor);
        return Transition(blocked, new WorkEvent.Blocked(Id, Owner, ConversationKey, now, reason));
    }

    public (WorkRun Next, WorkEvent.Unblocked Event) Unblock(string? resolutionPayload, DateTimeOffset now) => Phase switch
    {
        WorkPhaseState.BlockedPhase blocked => Transition(
            new WorkPhaseState.RunningPhase("Resumed", blocked.Done, Total, blocked.ResumeCursor),
            new WorkEvent.Unblocked(Id, Owner, ConversationKey, now, resolutionPayload ?? string.Empty)),
        _ => throw new InvalidOperationException($"Work '{Id}' is not blocked (current phase: '{Phase.PhaseName}')."),
    };

    public (WorkRun Next, WorkEvent.Finished? Event) Complete(DateTimeOffset now) => Phase switch
    {
        WorkPhaseState.CompletedPhase => (this, null),
        WorkPhaseState.RunningPhase => Finish(new WorkPhaseState.CompletedPhase(Title, now), now),
        _ => throw new InvalidOperationException($"Work '{Id}' is not running (current phase: '{Phase.PhaseName}')."),
    };

    public (WorkRun Next, WorkEvent.Finished? Event) Fail(string? error, DateTimeOffset now) => Phase switch
    {
        WorkPhaseState.FailedPhase => (this, null),
        _ => Finish(new WorkPhaseState.FailedPhase(error ?? "Work failed.", Retryable: true, Phase.CurrentCursor, now), now),
    };

    public (WorkRun Next, WorkEvent.Finished? Event) Cancel(string? cancelledBy, string? reason, DateTimeOffset now) => Phase switch
    {
        { IsTerminal: true } => (this, null),
        _ => Finish(new WorkPhaseState.CancelledPhase(FormatCancelActor(cancelledBy, reason), now), now),
    };

    public WorkSnapshot ToSnapshot() => Phase switch
    {
        WorkPhaseState.QueuedPhase q => Project(0, 0, null, q.QueuedAt, null, null),
        WorkPhaseState.RunningPhase r => Project(r.Done, r.Cursor, null, StartedAt, null, null),
        WorkPhaseState.BlockedPhase b => Project(b.Done, b.ResumeCursor, null, StartedAt, null, b.Reason.SummaryText),
        WorkPhaseState.CompletedPhase c => Project(Total, 0, null, StartedAt, c.CompletedAt, null),
        WorkPhaseState.FailedPhase f => Project(0, f.LastCursor, f.Error, StartedAt, f.FailedAt, null),
        WorkPhaseState.CancelledPhase x => Project(0, 0, $"Cancelled by {x.CancelledBy}", StartedAt, x.CancelledAt, null),
        _ => throw new UnreachableException($"Unhandled WorkPhaseState '{Phase.GetType().Name}'."),
    };

    private (WorkRun, TEvent) Transition<TEvent>(WorkPhaseState nextPhase, TEvent evt) where TEvent : WorkEvent
        => (this with { Phase = nextPhase }, evt);

    private (WorkRun, WorkEvent.Finished) Finish(WorkPhaseState terminalPhase, DateTimeOffset now)
        => (this with { Phase = terminalPhase }, new WorkEvent.Finished(Id, Owner, ConversationKey, now, terminalPhase));

    private WorkSnapshot Project(
        int done,
        long cursor,
        string? error,
        DateTimeOffset startedAt,
        DateTimeOffset? finishedAt,
        string? blockedPrompt)
        => new(Id, Owner, Key, Title, ConversationKey, Phase.PhaseName, done, Total, cursor, error, startedAt, finishedAt, Phase, blockedPrompt);

    private static string FormatCancelActor(string? cancelledBy, string? reason)
    {
        var actor = string.IsNullOrWhiteSpace(cancelledBy) ? "user" : cancelledBy.Trim();
        return string.IsNullOrWhiteSpace(reason) ? actor : $"{actor} ({reason.Trim()})";
    }
}

/// <summary>
/// Pure DDD Aggregate Root state for <see cref="WorkNeuron"/> (<c>brain/ai.work/default</c>).
/// Persisted via <c>Orleans.Journaling</c> (<c>DurableNeuronHostGrain</c> WAL) on an Orleans silo
/// and identically in-memory under <c>TestOS</c>.
/// </summary>
internal sealed record WorkIndexState
{
    public const int MaxActiveRuns = 4_096;
    public const int MaxTerminalRuns = 128;

    public WorkSnapshot[] Runs { get; init; } = [];

    public WorkSnapshot? FindSnapshot(WorkId id)
        => Array.Find(Runs, r => string.Equals(r.WorkId, id.Value, StringComparison.Ordinal));

    public WorkRun? FindRun(WorkId id)
        => FindSnapshot(id) is { } snap ? WorkRun.FromSnapshot(snap) : null;

    public WorkRun RequireRun(WorkId id)
        => FindRun(id) ?? throw new ArgumentException($"Work '{id}' was not found.", nameof(id));

    public WorkIndexState Upsert(WorkSnapshot updated)
        => this with { Runs = MergeCatalog(Runs, updated) };

    public static WorkSnapshot[] MergeCatalog(WorkSnapshot[] existing, WorkSnapshot updated)
    {
        var others = existing.Where(r => !string.Equals(r.WorkId, updated.WorkId, StringComparison.Ordinal));
        var isUpdatedActive = updated.IsActive;

        var active = others
            .Where(static r => r.IsActive)
            .TakeLast(isUpdatedActive ? MaxActiveRuns - 1 : MaxActiveRuns)
            .ToList();
        var terminal = others
            .Where(static r => !r.IsActive)
            .TakeLast(isUpdatedActive ? MaxTerminalRuns : MaxTerminalRuns - 1)
            .ToList();

        if (isUpdatedActive) { active.Add(updated); }
        else { terminal.Add(updated); }

        return [.. terminal, .. active];
    }
}

/// <summary>
/// Brain-scoped durable work aggregate neuron (<c>ai.work</c>) hosted natively on <c>DurableNeuronHostGrain</c>
/// (<c>Orleans.Journaling</c> WAL on silo, identical execution on <c>TestOS</c>).
/// </summary>
[Neuron("ai.work"), DurableNeuron]
internal sealed class WorkNeuron : Neuron<WorkIndexState>, IWork
{
    static WorkNeuron()
    {
        RuntimeProtocol.Register(WorkJsonContext.Default);
    }

    public async Task<WorkSnapshot> Begin(
        string owner,
        string key,
        string title,
        int total,
        string conversationKey,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();

        var id = WorkId.From(owner, key);
        var (run, started) = WorkRun.Begin(State.FindRun(id), owner, key, title, total, conversationKey, Context.Time.GetUtcNow());
        var snapshot = run.ToSnapshot();

        if (started is null)
        {
            await Publish(snapshot.ToChanged()).ConfigureAwait(true);
            return snapshot;
        }

        await CommitAsync(snapshot, started).ConfigureAwait(true);
        return snapshot;
    }

    public Task Advance(string workId, int done, long cursor, CancellationToken ct = default)
        => MutateAsync(new WorkId(workId), (run, now) => run.Advance(done, cursor, now), ct);

    public Task<WorkSnapshot> Block(string workId, WorkBlockReason reason, long resumeCursor = 0, CancellationToken ct = default)
        => MutateAsync(new WorkId(workId), (run, now) => run.Block(reason, resumeCursor, now), ct);

    public Task<WorkSnapshot> Unblock(string workId, string resolutionPayload, CancellationToken ct = default)
        => MutateAsync(new WorkId(workId), (run, now) => run.Unblock(resolutionPayload, now), ct);

    public async Task PublishEvent(string workId, WorkEvent evt, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        _ = new WorkId(workId);
        ArgumentNullException.ThrowIfNull(evt);
        await Publish(evt).ConfigureAwait(true);
    }

    public Task Complete(string workId, CancellationToken ct = default)
        => MutateAsync(new WorkId(workId), static (run, now) => run.Complete(now), ct);

    public Task Fail(string workId, string error, CancellationToken ct = default)
        => MutateAsync(new WorkId(workId), (run, now) => run.Fail(error, now), ct);

    public Task<WorkSnapshot> Cancel(string workId, string? reason = null, CancellationToken ct = default)
    {
        var caller = RequireSameBrain();
        var actor = caller.For?.Principal ?? caller.Actor.ToString();
        return MutateAsync(new WorkId(workId), (run, now) => run.Cancel(actor, reason, now), ct);
    }

    public Task<WorkSnapshot?> Inspect(string workId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        return Task.FromResult(State.FindSnapshot(new WorkId(workId)));
    }

    public Task<WorkSnapshot[]> List(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        return Task.FromResult(State.Runs);
    }

    internal static WorkSnapshot[] MergeRunCatalog(WorkSnapshot[] existing, WorkSnapshot updated)
        => WorkIndexState.MergeCatalog(existing, updated);

    internal static string IdOf(string owner, string key)
        => WorkId.From(owner, key).Value;

    private async Task<WorkSnapshot> MutateAsync<TEvent>(
        WorkId id,
        Func<WorkRun, DateTimeOffset, (WorkRun Next, TEvent? Event)> transition,
        CancellationToken ct)
        where TEvent : WorkEvent
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();

        var current = State.RequireRun(id);
        var (next, evt) = transition(current, Context.Time.GetUtcNow());
        var snapshot = next.ToSnapshot();
        if (evt is not null)
        {
            await CommitAsync(snapshot, evt).ConfigureAwait(true);
        }

        return snapshot;
    }

    private Task CommitAsync(WorkSnapshot snapshot, WorkEvent evt)
        => Save(State.Upsert(snapshot), [snapshot.ToChanged(), evt]);
}

// Preserved pinned Orleans wire identities (ContractManifest R-B4) for previously persisted clusters.
[Alias("ai.work.item-grain")]
internal interface IWorkItemGrain : IGrainWithStringKey
{
    Task<WorkSnapshot?> InspectAsync(CancellationToken ct = default);
}

[GrainType("ai.work.item")]
internal sealed class WorkItemGrain(IDurableStateManager stateManager) : DurableGrain, IWorkItemGrain
{
    private readonly IDurableValue<WorkSnapshot?> _snapshot = stateManager.GetOrAddValue<WorkSnapshot?>("snapshot");

    public Task<WorkSnapshot?> InspectAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(_snapshot.Value);
    }
}
