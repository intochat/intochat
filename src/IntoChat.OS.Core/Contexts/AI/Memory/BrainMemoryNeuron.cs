using DigitalBrain.Access;
using DigitalBrain.Neurons;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Thin application-layer read/write facade (<c>ai.brain-memory</c>) collapsing runtime memory reads
/// behind <see cref="IBrainMemory"/> and delegating pure shaping to <see cref="BrainMemoryHelpers"/>.
/// </summary>
[Neuron(IBrainMemory.NeuronType), StatelessNeuron]
internal sealed class BrainMemoryNeuron : Neuron, IBrainMemory
{
    public BrainMemoryNeuron(ILogger<BrainMemoryNeuron>? logger = null) => _ = logger;

    public async Task<BrainMemoryHit[]> SearchMemory(
        string query,
        string? person = null,
        string? fromIso = null,
        string? toIso = null,
        int limit = 8,
        CancellationToken ct = default)
    {
        RequireSameBrain();
        var bounded = Math.Clamp(limit, 1, 24);
        var scope = ActiveScope();

        var archive = Context.ClassOf("ai.personal-memory") is not null
            ? await Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey).Search(
                new PersonalMemorySearchRequest(Query: query ?? string.Empty, FromIso: fromIso, ToIso: toIso, Person: person, Limit: bounded),
                ct)
            : [];

        var memory = Context.ClassOf("ai.memory") is not null && !string.IsNullOrWhiteSpace(query)
            ? await Brain.Get<IMemory>(scope.ToString()).Search(query, bounded)
            : [];

        return BrainMemoryHelpers.MergeSearchHits(archive, memory, bounded);
    }

    public async Task<BrainMemoryDetail?> ReadMemoryDetail(string memoryIdOrRef, CancellationToken ct = default)
    {
        RequireSameBrain();
        if (string.IsNullOrWhiteSpace(memoryIdOrRef))
        {
            return null;
        }

        var target = memoryIdOrRef.Trim();
        var scope = ActiveScope();
        if (target.Contains('#', StringComparison.Ordinal) && Context.ClassOf("ai.memory") is not null)
        {
            var expanded = await Brain.Get<IMemory>(scope.ToString()).Expand(target, neighbors: 4);
            return new BrainMemoryDetail(expanded.Ref, expanded.Kind, expanded.Scope, expanded.Text, [], []);
        }

        if (Context.ClassOf("ai.personal-memory") is not null)
        {
            var entry = await Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey).ReadEntry(target, ct);
            if (entry is { Deleted: false })
            {
                return new BrainMemoryDetail(
                    entry.MemoryId,
                    entry.Kind.ToString(),
                    entry.Title,
                    BrainMemoryHelpers.FormatArchiveBody(entry),
                    entry.Decisions ?? [],
                    entry.ActionItems ?? []);
            }
        }

        if (Context.ClassOf("ai.memory") is not null)
        {
            var candidateRef = MemoryRecall.RefOf(scope.ToString(), target);
            try
            {
                var expanded = await Brain.Get<IMemory>(scope.ToString()).Expand(candidateRef, neighbors: 4);
                return new BrainMemoryDetail(expanded.Ref, expanded.Kind, expanded.Scope, expanded.Text, [], []);
            }
            catch (KeyNotFoundException)
            {
                return null;
            }
        }

        return null;
    }

    public async Task<string> RememberFactOrRule(
        string subject,
        string text,
        string kind = "fact",
        string scope = "owner",
        int importance = 7,
        CancellationToken ct = default)
    {
        _ = ct;
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        var mem = Brain.Get<IMemory>(ActiveScope().ToString());
        var normalizedKind = kind?.Trim().ToLowerInvariant() ?? "fact";

        return normalizedKind switch
        {
            "rule" => (await mem.RememberRule(subject, text, scope, importance)).Id,
            "preference" => (await mem.RememberPreference(scope, subject, text, importance)).Id,
            _ => (await mem.RememberFact(subject, text, importance)).Id,
        };
    }

    public async Task<bool> ForgetMemory(string memoryIdOrItemId, CancellationToken ct = default)
    {
        RequireSameBrain();
        if (string.IsNullOrWhiteSpace(memoryIdOrItemId))
        {
            return false;
        }

        var target = memoryIdOrItemId.Trim();
        if (MemoryRecall.TryParseRef(target, out var refScope, out var itemId) && Context.ClassOf("ai.memory") is not null)
        {
            return await Brain.Get<IMemory>(refScope.ToString()).Delete(itemId, ct);
        }

        var deletedAny = false;
        if (Context.ClassOf("ai.personal-memory") is not null)
        {
            deletedAny |= await Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey).ForgetEntry(target, ct);
        }

        if (Context.ClassOf("ai.memory") is not null)
        {
            deletedAny |= await Brain.Get<IMemory>(ActiveScope().ToString()).Delete(target, ct);
        }

        return deletedAny;
    }

    public async Task<string> UpsertWorkingNote(string slice = "scratchpad", string? content = null, CancellationToken ct = default)
    {
        _ = ct;
        RequireSameBrain();
        var scope = ActiveScope();
        var workingKey = scope.IsAgentAssignable ? scope.ToString() : IWorkingMemory.DefaultKey;
        var wm = Brain.Get<IWorkingMemory>(workingKey);
        var normalized = slice?.Trim().ToLowerInvariant() ?? "scratchpad";

        if (normalized is "user" or "soul" or "project")
        {
            var kind = normalized switch
            {
                "soul" => WorkingMemorySliceKind.Soul,
                "project" => WorkingMemorySliceKind.Project,
                _ => WorkingMemorySliceKind.User,
            };
            return content is null
                ? (await wm.GetSlice(kind))?.Content ?? string.Empty
                : (await wm.SetSlice(kind, content)).Content;
        }

        return content is null
            ? (await wm.Read()).LiveScratchpad.FormatMarkdown()
            : (await wm.UpsertScratchpad(WorkingMemorySection.EnvironmentNotes, content)).FormatMarkdown();
    }

    public Task<PersonBriefResult?> PersonBrief(string nameOrEmail, CancellationToken ct = default)
    {
        RequireSameBrain();
        return Context.ClassOf("ai.personal-memory") is null
            ? Task.FromResult<PersonBriefResult?>(null)
            : Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey).PersonBrief(nameOrEmail, ct);
    }

    public async Task<BrainMemoryTurnPack> AssembleTurnPack(
        string query,
        string? activeScope = "owner",
        int limit = 8,
        CancellationToken ct = default)
    {
        RequireSameBrain();
        var bounded = Math.Clamp(limit, 1, 20);
        var scope = MemoryScope.FromMethodScope(activeScope);

        var pack = Context.ClassOf("ai.memory") is not null
            ? await Brain.Get<IMemory>(scope.ToString()).RecallPack(query ?? string.Empty, activeScope: scope.ToString(), bounded).WaitAsync(ct)
            : null;
        var personal = Context.ClassOf("ai.personal-memory") is not null
            ? await Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey).BuildTurnContext(query ?? string.Empty, bounded, ct).WaitAsync(ct)
            : null;
        var workingKey = scope.IsAgentAssignable ? scope.ToString() : IWorkingMemory.DefaultKey;
        var userSlice = Context.ClassOf(IWorkingMemory.NeuronType) is not null
            ? await Brain.Get<IWorkingMemory>(workingKey).GetSlice(WorkingMemorySliceKind.User).WaitAsync(ct)
            : null;

        return MemoryContextProjector.Project(pack, personal, userSlice?.Content, bounded);
    }

    public async Task RecordSettledTurn(
        string conversationId,
        string runId,
        string agentId,
        string? userText,
        string? replyText,
        string? memoryScopeKey = null,
        string? squadScopeKey = null,
        CancellationToken ct = default)
    {
        RequireSameBrain();
        var summary = MemoryConsolidationNeuron.Episode(userText, replyText);
        if (summary.Length == 0)
        {
            return;
        }

        var agent = string.IsNullOrWhiteSpace(agentId) ? "agent" : agentId.Trim();
        if (Context.ClassOf("ai.memory") is not null)
        {
            if (MemoryScope.TryParseKey(memoryScopeKey, out var agentScope) && agentScope.IsAgentAssignable)
            {
                await Brain.Get<IMemory>(agentScope.ToString()).CaptureEpisode(agent, summary, importance: 6);
            }

            if (MemoryScope.TryParseKey(squadScopeKey, out var squadScope) && squadScope.Kind == MemoryScope.Variant.Squad)
            {
                await Brain.Get<IMemory>(squadScope.ToString()).CaptureEpisode(agent, summary, importance: 6);
            }
        }

        if (Context.ClassOf("ai.personal-memory") is not null)
        {
            var episode = BrainMemoryHelpers.BuildDailyArchiveEpisode(
                Id.Brain.Value, conversationId, runId, agent, userText, replyText, Context.Time.GetUtcNow());
            if (episode is not null)
            {
                await Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey).RecordEpisode(episode, ct);
            }
        }
    }

    private MemoryScope ActiveScope()
    {
        var key = Id.Key;
        return key == IBrainMemory.DefaultKey
            ? MemoryScope.Brain
            : MemoryScope.TryParseKey(key, out var scope) ? scope : MemoryScope.Brain;
    }
}
