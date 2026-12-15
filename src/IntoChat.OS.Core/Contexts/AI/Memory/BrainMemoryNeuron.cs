using System.Text;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Application-layer read/write facade (<c>ai.brain-memory</c>) over the two separate memory bounded contexts:
/// brain memory (one <see cref="IMemory"/> aggregate holding every <see cref="MemoryScope"/>) and the Personal Archive
/// (<see cref="IPersonalMemory"/> grains + vector/graph projections). It merges recall results explicitly on the read side
/// and issues each write once to the owning aggregate; it is not a mirror and holds no state. An optional runtime service
/// failing (a context not hosted) passes through as a value, never as a swallowed exception.
/// </summary>
[Neuron(IBrainMemory.NeuronType), StatelessNeuron]
internal sealed class BrainMemoryNeuron : Neuron, IBrainMemory
{
    public BrainMemoryNeuron(ILogger<BrainMemoryNeuron>? logger = null)
        => _ = logger;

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
                ct).ConfigureAwait(true)
            : [];

        var memory = Context.ClassOf("ai.memory") is not null && !string.IsNullOrWhiteSpace(query)
            ? await Brain.Get<IMemory>(scope.ToString()).Search(query, bounded).ConfigureAwait(true)
            : [];

        var merged = new List<BrainMemoryHit>(bounded * 2);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var hit in archive)
        {
            var id = !string.IsNullOrWhiteSpace(hit.MemoryId) ? hit.MemoryId : hit.Id;
            if (seen.Add(id))
            {
                merged.Add(new BrainMemoryHit(id, hit.Kind, hit.Title, hit.Snippet, hit.Score, hit.OccurredAt));
            }
        }

        foreach (var hit in memory)
        {
            if (seen.Add(hit.Ref))
            {
                merged.Add(new BrainMemoryHit(hit.Ref, hit.Kind, hit.Scope, hit.Snippet, hit.Score, hit.RecordedAt));
            }
        }

        return [.. merged
            .OrderByDescending(static h => h.Score)
            .ThenByDescending(static h => h.OccurredAt ?? DateTimeOffset.MinValue)
            .Take(bounded)];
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
            var expanded = await Brain.Get<IMemory>(scope.ToString()).Expand(target, neighbors: 4).ConfigureAwait(true);
            return new BrainMemoryDetail(expanded.Ref, expanded.Kind, expanded.Scope, expanded.Text, [], []);
        }

        if (Context.ClassOf("ai.personal-memory") is not null)
        {
            var entry = await Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey).ReadEntry(target, ct).ConfigureAwait(true);
            if (entry is { Deleted: false })
            {
                return new BrainMemoryDetail(
                    entry.MemoryId,
                    entry.Kind.ToString(),
                    entry.Title,
                    FormatArchiveBody(entry),
                    entry.Decisions ?? [],
                    entry.ActionItems ?? []);
            }
        }

        if (Context.ClassOf("ai.memory") is not null)
        {
            var candidateRef = MemoryRecall.RefOf(scope.ToString(), target);
            try
            {
                var expanded = await Brain.Get<IMemory>(scope.ToString()).Expand(candidateRef, neighbors: 4).ConfigureAwait(true);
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
            "rule" => (await mem.RememberRule(subject, text, scope, importance).ConfigureAwait(true)).Id,
            "preference" => (await mem.RememberPreference(scope, subject, text, importance).ConfigureAwait(true)).Id,
            _ => (await mem.RememberFact(subject, text, importance).ConfigureAwait(true)).Id,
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
            return await Brain.Get<IMemory>(refScope.ToString()).Delete(itemId, ct).ConfigureAwait(true);
        }

        var deletedAny = false;
        if (Context.ClassOf("ai.personal-memory") is not null)
        {
            deletedAny |= await Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey).ForgetEntry(target, ct).ConfigureAwait(true);
        }

        if (Context.ClassOf("ai.memory") is not null)
        {
            deletedAny |= await Brain.Get<IMemory>(ActiveScope().ToString()).Delete(target, ct).ConfigureAwait(true);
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
            if (content is null)
            {
                return (await wm.GetSlice(kind).ConfigureAwait(true))?.Content ?? string.Empty;
            }

            var saved = await wm.SetSlice(kind, content).ConfigureAwait(true);
            return saved.Content;
        }

        if (content is null)
        {
            var snapshot = await wm.Read().ConfigureAwait(true);
            return snapshot.LiveScratchpad.FormatMarkdown();
        }

        var updated = await wm.UpsertScratchpad(WorkingMemorySection.EnvironmentNotes, content).ConfigureAwait(true);
        return updated.FormatMarkdown();
    }

    public Task<PersonBriefResult?> PersonBrief(string nameOrEmail, CancellationToken ct = default)
    {
        RequireSameBrain();
        if (Context.ClassOf("ai.personal-memory") is null)
        {
            return Task.FromResult<PersonBriefResult?>(null);
        }

        return Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey).PersonBrief(nameOrEmail, ct);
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
            ? await Brain.Get<IMemory>(scope.ToString()).RecallPack(query ?? string.Empty, activeScope: scope.ToString(), bounded).WaitAsync(ct).ConfigureAwait(true)
            : null;
        var personal = Context.ClassOf("ai.personal-memory") is not null
            ? await Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey).BuildTurnContext(query ?? string.Empty, bounded, ct).WaitAsync(ct).ConfigureAwait(true)
            : null;
        var workingKey = scope.IsAgentAssignable ? scope.ToString() : IWorkingMemory.DefaultKey;
        var userSlice = Context.ClassOf(IWorkingMemory.NeuronType) is not null
            ? await Brain.Get<IWorkingMemory>(workingKey).GetSlice(WorkingMemorySliceKind.User).WaitAsync(ct).ConfigureAwait(true)
            : null;

        return MemoryContextProjector.Project(pack, personal, userSlice?.Content, bounded);
    }

    /// <summary>
    /// One post-turn consolidation: the brain memory aggregate records the scoped episode once, and the Personal Archive
    /// records its own rolling daily episode once. Neither write is a mirror of the other: each context owns its record.
    /// </summary>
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
        _ = squadScopeKey;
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
                await Brain.Get<IMemory>(agentScope.ToString()).CaptureEpisode(agent, summary, importance: 6).ConfigureAwait(true);
            }

            if (MemoryScope.TryParseKey(squadScopeKey, out var squadScope) && squadScope.Kind == MemoryScope.Variant.Squad)
            {
                await Brain.Get<IMemory>(squadScope.ToString()).CaptureEpisode(agent, summary, importance: 6).ConfigureAwait(true);
            }
        }

        if (Context.ClassOf("ai.personal-memory") is not null)
        {
            await WriteArchiveTurnAsync(conversationId, runId, agent, userText, replyText, ct).ConfigureAwait(true);
        }
    }

    private Task WriteArchiveTurnAsync(string conversationId, string runId, string agent, string? userText, string? replyText, CancellationToken ct)
    {
        var now = Context.Time.GetUtcNow();
        var ownerName = Id.Brain.Value;
        var chunks = new List<MemoryTurnChunkInput>(2);
        if (!string.IsNullOrWhiteSpace(userText))
        {
            chunks.Add(new MemoryTurnChunkInput($"turn-u-{runId}", ownerName, ownerName, IsOwner: true, userText.Trim(), now));
        }
        if (!string.IsNullOrWhiteSpace(replyText))
        {
            chunks.Add(new MemoryTurnChunkInput($"turn-a-{runId}", agent, agent, IsOwner: false, replyText.Trim(), now));
        }
        if (chunks.Count == 0)
        {
            return Task.CompletedTask;
        }

        // One rolling daily conversation episode grain ("daily-{conversationId}-{yyyy-MM-dd}") owned by the Archive.
        var dailyEpisodeId = $"daily-{conversationId}-{now:yyyy-MM-dd}";
        return Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey).RecordEpisode(
            new MemoryEpisodeInput(
                EpisodeId: dailyEpisodeId,
                ConversationId: conversationId,
                Kind: MemorySourceKind.AssistantChat,
                Trust: MemoryTrustLevel.OwnerDirect,
                Title: $"Chat with {agent} ({now:yyyy-MM-dd})",
                StartedAt: now,
                EndedAt: now,
                Participants: [ownerName, agent],
                Chunks: [.. chunks]),
            ct);
    }

    private MemoryScope ActiveScope()
    {
        var key = Id.Key;
        if (key == IBrainMemory.DefaultKey)
        {
            return MemoryScope.Brain;
        }

        return MemoryScope.TryParseKey(key, out var scope) ? scope : MemoryScope.Brain;
    }

    private static string FormatArchiveBody(IntoChat.OS.Modules.AI.Memory.MemoryEntryRecord entry)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(entry.Summary))
        {
            sb.AppendLine(entry.Summary.Trim());
        }
        if (entry.Transcript is { Length: > 0 } transcript)
        {
            if (sb.Length > 0) { sb.AppendLine(); }
            foreach (var u in transcript.Take(32))
            {
                sb.Append('[').Append(u.OccurredAt.ToString("HH:mm")).Append(' ').Append(u.SpeakerName).Append("]: ").AppendLine(u.Text);
            }
        }
        return sb.ToString().Trim();
    }
}
