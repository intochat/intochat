using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>One durable work item, independent of what the work imports or indexes.</summary>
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
    DateTimeOffset? FinishedAt);

/// <summary>Published whenever a work item begins, advances, completes or fails.</summary>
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
    string? Error) : Signal;

/// <summary>
/// Generic long-running work capability. A behavior script owns the concrete work (Calendar, Plaud, indexing,
/// …); this neuron owns only its lifecycle, progress, cursor and durable status.
/// </summary>
[NeuronAlias("ai.work"), DefaultNeuronType("ai.work"), DefaultNeuronKey(DefaultKey)]
public interface IWork
{
    const string DefaultKey = "default";

    /// <summary>
    /// Starts the work named by <paramref name="owner"/> and <paramref name="key"/>, or resumes it when it is
    /// already running. The id is deterministic, so a restarted script finds its own work again.
    /// </summary>
    Task<WorkSnapshot> Begin(
        string owner,
        string key,
        string title,
        int total,
        string conversationKey,
        CancellationToken ct = default);

    Task Advance(string workId, int done, long cursor, CancellationToken ct = default);

    Task Complete(string workId, CancellationToken ct = default);

    Task Fail(string workId, string error, CancellationToken ct = default);

    [ReadOnlyCall, Interleaves]
    Task<WorkSnapshot[]> List(CancellationToken ct = default);
}
