using IntoChat.AI.Memory;
using IntoChat.Sdk.Memory;
using Orleans.Runtime;

namespace IntoChat.Memory.Internal;

[GrainType(IBrainMemory.NeuronType)]
internal sealed class BrainMemoryCompatibility(
    [PersistentState("memory-ledger", "brain-state")] IPersistentState<MemoryLedgerState> state) : Neuron<MemoryLedgerState>(state), IBrainMemory
{
    public Task<BrainMemoryHit[]> SearchMemory(string query, string? person = null, string? fromIso = null, string? toIso = null, int limit = 8, CancellationToken ct = default)
    {
        var hits = State.Entries.Values
            .Where(e => string.IsNullOrWhiteSpace(query)
                || e.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || e.Summary.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Take(Math.Max(1, limit))
            .Select(e => new BrainMemoryHit(e.MemoryId, e.Kind, e.Title, e.Summary, 1.0, e.OccurredAt))
            .ToArray();
        return Task.FromResult(hits);
    }

    public Task<BrainMemoryDetail?> ReadMemoryDetail(string memoryIdOrRef, CancellationToken ct = default)
    {
        if (!State.Entries.TryGetValue(memoryIdOrRef, out var entry))
        {
            return Task.FromResult<BrainMemoryDetail?>(null);
        }

        return Task.FromResult<BrainMemoryDetail?>(new BrainMemoryDetail(entry.MemoryId, entry.Kind, entry.Title, entry.Summary, [], []));
    }

    public Task<BrainMemoryHit[]> ExpandMemoryNeighbors(string memoryId, int limit = 6, CancellationToken ct = default)
        => Task.FromResult<BrainMemoryHit[]>([]);

    public Task<string?> ReadMemoryTranscript(string memoryId, CancellationToken ct = default)
        => Task.FromResult(State.Entries.TryGetValue(memoryId, out var entry) ? entry.VerbatimQuote ?? entry.Summary : null);

    public async Task<bool> UpdateMemory(string memoryId, string subject, string text, string? kind = null, int? importance = null, CancellationToken ct = default)
    {
        if (!State.Entries.TryGetValue(memoryId, out var existing))
        {
            return false;
        }

        State.Entries[memoryId] = existing with
        {
            Title = subject,
            Summary = text,
            Kind = kind ?? existing.Kind,
            Importance = importance ?? existing.Importance,
        };
        await Save(State, []);
        return true;
    }

    public Task<int> ImportMemoryArchive(string format, string payload, string scope = "owner", CancellationToken ct = default)
        => Task.FromResult(0);

    public async Task<string> RememberFactOrRule(string subject, string text, string kind = "fact", string scope = "owner", int importance = 7, CancellationToken ct = default)
    {
        var id = $"mem-{Guid.NewGuid():N}";
        State.Entries[id] = new MemoryRecord(
            id,
            MemoryScope.FromMethodScope(scope),
            kind,
            subject,
            text,
            [],
            text,
            importance,
            Clock.GetUtcNow());
        await Save(State, []);
        return id;
    }

    public async Task<bool> ForgetMemory(string memoryIdOrItemId, CancellationToken ct = default)
    {
        if (!State.Entries.Remove(memoryIdOrItemId))
        {
            return false;
        }

        await Save(State, []);
        return true;
    }

    public async Task<string> UpsertWorkingNote(string slice = "scratchpad", string? content = null, CancellationToken ct = default)
    {
        if (content is not null)
        {
            State.WorkingNotes[slice] = content;
            await Save(State, []);
            return content;
        }

        return State.WorkingNotes.TryGetValue(slice, out var existing) ? existing : string.Empty;
    }

    public Task<PersonBriefResult?> PersonBrief(string nameOrEmail, CancellationToken ct = default)
        => Task.FromResult<PersonBriefResult?>(null);

    public Task<BrainMemoryTurnPack> AssembleTurnPack(string query, string? activeScope = "owner", int limit = 8, CancellationToken ct = default)
    {
        var rules = State.Entries.Values
            .Where(e => string.Equals(e.Kind, "rule", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Summary)
            .ToArray();
        var prefs = State.Entries.Values
            .Where(e => string.Equals(e.Kind, "preference", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Summary)
            .ToArray();
        return Task.FromResult(new BrainMemoryTurnPack(rules, prefs, [], string.Join('\n', rules)));
    }

    public Task RecordSettledTurn(
        string conversationId, string runId, string agentId, string? userText, string? replyText,
        string? memoryScopeKey = null, string? squadScopeKey = null, CancellationToken ct = default)
        => Task.CompletedTask;
}
