using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.AI.Memory;

public sealed record WorkCursorEntry(string Owner, string Key, long Value);

public sealed record WorkCursorState
{
    public WorkCursorEntry[] Entries { get; init; } = [];
}

[Neuron("ai.work-cursor")]
internal sealed class WorkCursorNeuron : Neuron<WorkCursorState>, IWorkCursor
{
    public Task<long> Get(string owner, string key, CancellationToken ct = default)
    {
        RequireSameBrain();
        var entry = State.Entries.FirstOrDefault(
            e => string.Equals(e.Owner, owner, StringComparison.Ordinal) &&
                 string.Equals(e.Key, key, StringComparison.Ordinal));
        return Task.FromResult(entry?.Value ?? 0);
    }

    public async Task Set(string owner, string key, long value, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        var entries = State.Entries
            .Where(e => !(string.Equals(e.Owner, owner, StringComparison.Ordinal) &&
                          string.Equals(e.Key, key, StringComparison.Ordinal)))
            .Append(new WorkCursorEntry(owner, key, value))
            .ToArray();

        await Save(State with { Entries = entries }, new WorkCursorSet(owner, key, value)).ConfigureAwait(true);
    }
}
