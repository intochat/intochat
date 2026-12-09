using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.AI.Memory;

internal sealed record WorkRunRecord(
    string Id,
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

internal sealed record WorkState
{
    public WorkRunRecord[] Runs { get; init; } = [];
}

[Neuron("ai.work")]
internal sealed class WorkNeuron : Neuron<WorkState>, IWork
{
    private const string Running = "running";
    private const string Completed = "completed";
    private const string Failed = "failed";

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
        var existing = State.Runs.FirstOrDefault(r => string.Equals(r.Id, workId, StringComparison.Ordinal));
        if (existing is { Phase: Running })
        {
            var resumed = ToSnapshot(existing);
            await Publish(Changed(resumed)).ConfigureAwait(true);
            return resumed;
        }

        var next = new WorkRunRecord(
            workId,
            owner.Trim(),
            key.Trim(),
            title,
            conversationKey.Trim(),
            Running,
            0,
            Math.Max(0, total),
            0,
            null,
            Context.Time.GetUtcNow(),
            null);
        await Save(State with { Runs = Keep(State.Runs, next) }, Changed(ToSnapshot(next))).ConfigureAwait(true);
        return ToSnapshot(next);
    }

    public async Task Advance(string workId, int done, long cursor, CancellationToken ct = default)
    {
        RequireSameBrain();
        var run = Find(workId);
        if (!string.Equals(run.Phase, Running, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Work '{workId}' is not running.");
        }

        var next = run with
        {
            Done = Math.Max(0, Math.Min(done, run.Total)),
            Cursor = cursor,
        };
        await Save(State with { Runs = Keep(State.Runs, next) }, Changed(ToSnapshot(next))).ConfigureAwait(true);
    }

    public async Task Complete(string workId, CancellationToken ct = default)
    {
        RequireSameBrain();
        var run = Find(workId);
        if (string.Equals(run.Phase, Completed, StringComparison.Ordinal))
        {
            return;
        }
        if (!string.Equals(run.Phase, Running, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Work '{workId}' is not running.");
        }

        var next = run with
        {
            Phase = Completed,
            Done = run.Total,
            Error = null,
            FinishedAt = Context.Time.GetUtcNow(),
        };
        await Save(State with { Runs = Keep(State.Runs, next) }, Changed(ToSnapshot(next))).ConfigureAwait(true);
    }

    public async Task Fail(string workId, string error, CancellationToken ct = default)
    {
        RequireSameBrain();
        var run = Find(workId);
        if (string.Equals(run.Phase, Failed, StringComparison.Ordinal))
        {
            return;
        }

        var next = run with
        {
            Phase = Failed,
            Error = error,
            FinishedAt = Context.Time.GetUtcNow(),
        };
        await Save(State with { Runs = Keep(State.Runs, next) }, Changed(ToSnapshot(next))).ConfigureAwait(true);
    }

    public Task<WorkSnapshot[]> List(CancellationToken ct = default)
    {
        RequireSameBrain();
        return Task.FromResult(State.Runs.Select(ToSnapshot).ToArray());
    }

    private WorkRunRecord Find(string workId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workId);
        return State.Runs.FirstOrDefault(r => string.Equals(r.Id, workId.Trim(), StringComparison.Ordinal))
            ?? throw new ArgumentException($"Work '{workId}' was not found.", nameof(workId));
    }

    private static WorkRunRecord[] Keep(WorkRunRecord[] runs, WorkRunRecord next)
        => [.. runs.Where(r => !string.Equals(r.Id, next.Id, StringComparison.Ordinal)).TakeLast(63), next];

    private static string IdOf(string owner, string key)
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
        work.Error);

    private static WorkSnapshot ToSnapshot(WorkRunRecord run) => new(
        run.Id,
        run.Owner,
        run.Key,
        run.Title,
        run.ConversationKey,
        run.Phase,
        run.Done,
        run.Total,
        run.Cursor,
        run.Error,
        run.StartedAt,
        run.FinishedAt);
}
