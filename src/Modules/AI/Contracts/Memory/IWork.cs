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
    string? BlockedPrompt = null);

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
