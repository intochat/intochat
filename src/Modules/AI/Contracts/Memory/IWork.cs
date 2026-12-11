using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>One durable work item snapshot, carrying both flat compatibility fields and the typed <see cref="State"/> discriminated union.</summary>
public sealed record WorkSnapshot(
    string WorkId,
    string Owner,
    string Key,
    string Title,
    string ConversationKey,
    string Phase,
    int Done,
    int Total,
    long Cursor,
    string? Error,
    DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt,
    WorkPhaseState? State = null,
    string? BlockedPrompt = null)
{
    /// <summary>
    /// Resolves the strongly typed <see cref="WorkPhaseState"/> discriminated union, synthesizing it cleanly
    /// if deserialized from a flat legacy wire payload without <see cref="State"/>.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public WorkPhaseState TypedPhase => State ?? Phase switch
    {
        "running" => new WorkPhaseState.RunningPhase(Title, Done, Total, Cursor),
        "blocked" => new WorkPhaseState.BlockedPhase(new WorkBlockReason.UserInputBlock(BlockedPrompt ?? Title, []), StartedAt, Done, Total, Cursor),
        "completed" => new WorkPhaseState.CompletedPhase(Title, FinishedAt ?? StartedAt),
        "failed" => new WorkPhaseState.FailedPhase(Error ?? "Work failed.", Retryable: true, Cursor, FinishedAt ?? StartedAt),
        "cancelled" => new WorkPhaseState.CancelledPhase(Error ?? "user", FinishedAt ?? StartedAt),
        _ => new WorkPhaseState.QueuedPhase(StartedAt),
    };

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsActive => TypedPhase.IsActive;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsTerminal => TypedPhase.IsTerminal;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsCompleted => TypedPhase.IsCompleted;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsCancelled => TypedPhase.IsCancelled;

    public WorkChanged ToChanged() => new(
        WorkId,
        Owner,
        Key,
        Title,
        ConversationKey,
        Phase,
        Done,
        Total,
        Error,
        BlockedPrompt);
}

/// <summary>Published whenever a work item begins, advances, blocks, unblocks, completes, or fails.</summary>
[Signal("work.changed")]
public sealed record WorkChanged(
    string WorkId,
    string Owner,
    string Key,
    string Title,
    string ConversationKey,
    string Phase,
    int Done,
    int Total,
    string? Error,
    string? BlockedPrompt = null) : Signal;

/// <summary>
/// First-class durable work capability backed by one <c>DurableGrain</c> (<c>WorkItemGrain</c>) per <c>{brainId}/{workId}</c>
/// on an Orleans silo (with append-blob WAL journaling + <c>Orleans.Streams</c> synchronization), plus seamless <c>TestOS</c> execution.
/// </summary>
[NeuronAlias("ai.work"), DefaultNeuronType("ai.work"), DefaultNeuronKey(DefaultKey)]
public interface IWork
{
    const string DefaultKey = "default";

    Task<WorkSnapshot> Begin(
        string owner,
        string key,
        string title,
        int total,
        string conversationKey,
        CancellationToken ct = default);

    Task Advance(string workId, int done, long cursor, CancellationToken ct = default);

    Task<WorkSnapshot> Block(string workId, WorkBlockReason reason, long resumeCursor = 0, CancellationToken ct = default);

    Task<WorkSnapshot> Unblock(string workId, string resolutionPayload, CancellationToken ct = default);

    Task PublishEvent(string workId, WorkEvent evt, CancellationToken ct = default);

    Task Complete(string workId, CancellationToken ct = default);

    Task Fail(string workId, string error, CancellationToken ct = default);

    Task<WorkSnapshot> Cancel(string workId, string? reason = null, CancellationToken ct = default);

    [ReadOnlyCall, Interleaves]
    Task<WorkSnapshot?> Inspect(string workId, CancellationToken ct = default);

    [ReadOnlyCall, Interleaves]
    Task<WorkSnapshot[]> List(CancellationToken ct = default);
}
