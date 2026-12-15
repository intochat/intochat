using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using IntoChat.OS.UI;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Thin Actor shell for the per-memory DDD Aggregate Root (<c>brain/ai.memory-entry/{memoryId}</c>).
/// All domain invariants, transcript merges, and refusal rules live in <see cref="MemoryEntryNeuronState"/>.
/// </summary>
[Neuron(IMemoryEntry.Type, State = "memory-entry")]
internal sealed class MemoryEntryNeuron : Neuron<MemoryEntryNeuronState>, IMemoryEntry
{
    public Task<MemoryEntryRecord?> Read(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        return Task.FromResult(State.ReadActive());
    }

    public async Task<MemoryEntryRecord> Record(MemoryEntryWrite input, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var caller = RequireSameBrain();
        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrWhiteSpace(input.Title);

        var decision = State.DecideRecord(new MemoryId(Id.Key), input, caller.Actor, Context.Time.GetUtcNow());
        // Bulk imported archive items (Calendar/Plaud history) use state-only Store(next) so multi-thousand-row imports
        // commit each IMemoryEntry record in O(1) without flooding the brain's signal outbox with unsubscribed events.
        if (input.Trust == MemoryTrustLevel.ImportedHistory)
        {
            if (decision.IsRefused)
            {
                throw new RuleViolationException(decision.Rejection);
            }

            await Store(decision.Next).ConfigureAwait(true);
            return decision.Next!.Record!;
        }

        await CommitOrThrowAsync(decision).ConfigureAwait(true);
        return decision.Next!.Record!;
    }

    public async Task<bool> Forget(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var caller = RequireSameBrain();

        var decision = State.DecideForget(caller.Actor, Context.Time.GetUtcNow());
        if (decision.IsRefused)
        {
            throw new RuleViolationException(decision.Rejection);
        }

        if (decision.Events.Count == 0)
        {
            return false;
        }

        await Save(decision.Next, decision.Events).ConfigureAwait(true);
        return true;
    }

    private async Task CommitOrThrowAsync(Decision<MemoryEntryNeuronState> decision)
    {
        if (decision.IsRefused)
        {
            throw new RuleViolationException(decision.Rejection);
        }

        if (decision.Events.Count > 0)
        {
            await Save(decision.Next, decision.Events).ConfigureAwait(true);
        }
        else
        {
            await Store(decision.Next).ConfigureAwait(true);
        }
    }
}
