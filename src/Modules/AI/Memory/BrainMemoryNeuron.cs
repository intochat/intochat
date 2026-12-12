using System.Text;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Unified Memory Bounded Context coordinator (<c>ai.brain-memory</c>) collapsing multi-silo pre-turn recall
/// and post-turn consolidation into single-hop entry points while delegating durable storage to existing
/// <see cref="IMemory"/>, <see cref="IPersonalMemory"/>, and <see cref="IWorkingMemory"/> grains so zero
/// persisted user state or grain identities are broken.
/// </summary>
[Neuron(IBrainMemory.NeuronType), StatelessNeuron]
internal sealed class BrainMemoryNeuron(
    EdgeAuthority? edgeAuthority = null,
    ILogger<BrainMemoryNeuron>? logger = null) : Neuron, IBrainMemory
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<BrainMemoryNeuron>.Instance;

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
        var scopedScope = ResolveActiveMemoryScope();

        var personalTask = Context.ClassOf("ai.personal-memory") is not null
            ? Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey).Search(
                new PersonalMemorySearchRequest(
                    Query: query ?? string.Empty,
                    FromIso: fromIso,
                    ToIso: toIso,
                    Person: person,
                    Limit: bounded),
                ct)
            : Task.FromResult<PersonalMemoryHit[]>([]);

        var scopedTask = Context.ClassOf("ai.memory") is not null && !string.IsNullOrWhiteSpace(query)
            ? Brain.Get<IMemory>(scopedScope).Search(query, bounded)
            : Task.FromResult<MemorySearchHit[]>([]);

        await Task.WhenAll(personalTask, scopedTask).ConfigureAwait(true);

        var merged = new List<BrainMemoryHit>(bounded * 2);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var hit in await personalTask.ConfigureAwait(true))
        {
            var id = !string.IsNullOrWhiteSpace(hit.MemoryId) ? hit.MemoryId : hit.Id;
            if (seen.Add(id))
            {
                merged.Add(new BrainMemoryHit(id, hit.Kind, hit.Title, hit.Snippet, hit.Score, hit.OccurredAt));
            }
        }

        foreach (var hit in await scopedTask.ConfigureAwait(true))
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
        if (target.Contains('#', StringComparison.Ordinal) && Context.ClassOf("ai.memory") is not null)
        {
            var scope = ResolveActiveMemoryScope();
            var expanded = await Brain.Get<IMemory>(scope).Expand(target, neighbors: 4).ConfigureAwait(true);
            return new BrainMemoryDetail(expanded.Ref, expanded.Kind, expanded.Scope, expanded.Text, [], []);
        }

        if (Context.ClassOf("ai.personal-memory") is not null)
        {
            var entry = await Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey).ReadEntry(target, ct).ConfigureAwait(true);
            if (entry is { Deleted: false })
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
                        sb.Append('[').Append(u.OccurredAt.ToString("HH:mm")).Append(' ').Append(u.SpeakerName).Append("]: ")
                            .AppendLine(u.Text);
                    }
                }

                return new BrainMemoryDetail(
                    entry.MemoryId,
                    entry.Kind.ToString(),
                    entry.Title,
                    sb.ToString().Trim(),
                    entry.Decisions ?? [],
                    entry.ActionItems ?? []);
            }
        }

        if (Context.ClassOf("ai.memory") is not null)
        {
            var scope = ResolveActiveMemoryScope();
            var candidateRef = MemoryNeuron.RefOf(scope, target);
            try
            {
                var expanded = await Brain.Get<IMemory>(scope).Expand(candidateRef, neighbors: 4).ConfigureAwait(true);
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

        var memoryScope = ResolveActiveMemoryScope();
        var mem = Brain.Get<IMemory>(memoryScope);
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
        if (MemoryNeuron.TryParseRef(target, out var refScope, out var itemId) && Context.ClassOf("ai.memory") is not null)
        {
            return await Brain.Get<IMemory>(refScope).Delete(itemId, ct).ConfigureAwait(true);
        }

        var deletedAny = false;
        if (Context.ClassOf("ai.personal-memory") is not null)
        {
            deletedAny |= await Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey).ForgetEntry(target, ct).ConfigureAwait(true);
        }

        if (Context.ClassOf("ai.memory") is not null)
        {
            deletedAny |= await Brain.Get<IMemory>(ResolveActiveMemoryScope()).Delete(target, ct).ConfigureAwait(true);
        }

        return deletedAny;
    }

    public async Task<string> UpsertWorkingNote(string slice = "scratchpad", string? content = null, CancellationToken ct = default)
    {
        _ = ct;
        RequireSameBrain();
        var wm = Brain.Get<IWorkingMemory>(ResolveActiveMemoryScope());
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

        var packTask = Context.ClassOf("ai.memory") is not null
            ? TrySafeAsync(() => Brain.Get<IMemory>(IMemory.DefaultKey).RecallPack(query ?? string.Empty, activeScope, bounded).WaitAsync(ct))
            : Task.FromResult<MemoryRecallPack?>(null);

        var personalTask = Context.ClassOf("ai.personal-memory") is not null
            ? TrySafeAsync(() => Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey).BuildTurnContext(query ?? string.Empty, bounded, ct).WaitAsync(ct))
            : Task.FromResult<PersonalTurnContext?>(null);

        var userSliceTask = Context.ClassOf(IWorkingMemory.NeuronType) is not null
            ? TrySafeAsync(() => Brain.Get<IWorkingMemory>(IWorkingMemory.DefaultKey).GetSlice(WorkingMemorySliceKind.User).WaitAsync(ct))
            : Task.FromResult<WorkingMemorySlice?>(null);

        await Task.WhenAll(packTask, personalTask, userSliceTask).ConfigureAwait(true);

        var pack = await packTask.ConfigureAwait(true);
        var personal = await personalTask.ConfigureAwait(true);
        var userSlice = (await userSliceTask.ConfigureAwait(true))?.Content;

        var standingRules = (pack?.OwnerRules ?? [])
            .Where(static r => !string.IsNullOrWhiteSpace(r.Body))
            .Select(static r => r.Body.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var learnedPrefs = new List<string>();
        if (!string.IsNullOrWhiteSpace(userSlice))
        {
            foreach (var line in userSlice.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                learnedPrefs.Add(line.TrimStart('-', ' '));
            }
        }
        if (personal?.LearnedPreferences is { Length: > 0 } graphPrefs)
        {
            foreach (var pref in graphPrefs)
            {
                if (!string.IsNullOrWhiteSpace(pref) && !learnedPrefs.Any(existing => existing.Contains(pref, StringComparison.OrdinalIgnoreCase)))
                {
                    learnedPrefs.Add(pref.Trim());
                }
            }
        }

        var recallLines = new List<string>();
        if (pack?.RecalledItems is { Length: > 0 } items)
        {
            foreach (var hit in items)
            {
                if (!string.IsNullOrWhiteSpace(hit.Text))
                {
                    recallLines.Add("- " + hit.Text.Trim());
                }
            }
        }
        if (personal?.GraphContextLines is { Length: > 0 } graphLines)
        {
            foreach (var line in graphLines)
            {
                if (!string.IsNullOrWhiteSpace(line))
                {
                    recallLines.Add("- [Graph] " + line.Trim());
                }
            }
        }
        if (personal?.EpisodicHits is { Length: > 0 } epHits)
        {
            foreach (var hit in epHits)
            {
                var datePrefix = hit.OccurredAt is { } ts ? $"[{ts:yyyy-MM-dd HH:mm}] " : string.Empty;
                var idTag = !string.IsNullOrWhiteSpace(hit.MemoryId) ? $" (memoryId={hit.MemoryId})" : string.Empty;
                var line = $"- {datePrefix}[{hit.Kind}{idTag}] {hit.Title}: {hit.Snippet}".Trim();
                if (!recallLines.Contains(line, StringComparer.Ordinal))
                {
                    recallLines.Add(line);
                }
            }
        }

        var sb = new StringBuilder();
        if (standingRules.Length > 0)
        {
            sb.AppendLine("Standing owner rules (always follow):");
            foreach (var rule in standingRules)
            {
                sb.Append("- ").AppendLine(rule);
            }
        }

        if (learnedPrefs.Count > 0)
        {
            if (sb.Length > 0) { sb.AppendLine(); }
            sb.AppendLine("Learned owner profile & preferences:");
            foreach (var pref in learnedPrefs.Take(12))
            {
                sb.Append("- ").AppendLine(pref);
            }
        }

        if (recallLines.Count > 0)
        {
            if (sb.Length > 0) { sb.AppendLine(); }
            sb.AppendLine("Relevant personal memory (conversations, calls, meetings):");
            foreach (var line in recallLines.Take(bounded))
            {
                sb.AppendLine(line);
            }
        }

        return new BrainMemoryTurnPack(
            StandingRules: standingRules,
            LearnedPreferences: [.. learnedPrefs.Take(12)],
            RecalledLines: [.. recallLines.Take(bounded)],
            FormattedInstructionsBlock: sb.ToString().Trim());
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

        using var moduleScope = edgeAuthority?.Enter(edgeAuthority.Module(AIModule.ModuleName, Id.Brain));

        if (Context.ClassOf("ai.memory") is not null)
        {
            if (MemoryScopes.IsAgentAssignable(memoryScopeKey))
            {
                await TrySafeVoidAsync(() => Brain.Get<IMemory>(memoryScopeKey!)
                    .CaptureEpisode(string.IsNullOrWhiteSpace(agentId) ? "agent" : agentId.Trim(), summary, importance: 6))
                    .ConfigureAwait(true);
            }

            if (MemoryScopes.TryParse(squadScopeKey, out var kind, out _) && kind == MemoryScopeKind.SquadShared)
            {
                await TrySafeVoidAsync(() => Brain.Get<IMemory>(squadScopeKey!)
                    .CaptureEpisode(string.IsNullOrWhiteSpace(agentId) ? "agent" : agentId.Trim(), summary, importance: 6))
                    .ConfigureAwait(true);
            }
        }

        if (Context.ClassOf("ai.personal-memory") is not null)
        {
            var now = Context.Time.GetUtcNow();
            var ownerName = Id.Brain.Value;
            var agentName = string.IsNullOrWhiteSpace(agentId) ? "assistant" : agentId.Trim();
            var chunks = new List<MemoryTurnChunkInput>(2);
            if (!string.IsNullOrWhiteSpace(userText))
            {
                chunks.Add(new MemoryTurnChunkInput($"turn-u-{runId}", ownerName, ownerName, IsOwner: true, userText.Trim(), now));
            }
            if (!string.IsNullOrWhiteSpace(replyText))
            {
                chunks.Add(new MemoryTurnChunkInput($"turn-a-{runId}", agentName, agentName, IsOwner: false, replyText.Trim(), now));
            }

            if (chunks.Count > 0)
            {
                // Single rolling daily conversation episode grain ("daily-{conversationId}-{yyyy-MM-dd}") instead of
                // double-writing both conv:{conversationId} AND ep:turn-{conversationId}-{runId} on every single turn!
                var dailyEpisodeId = $"daily-{conversationId}-{now:yyyy-MM-dd}";
                await TrySafeVoidAsync(() => Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey)
                    .RecordEpisode(
                        new MemoryEpisodeInput(
                            EpisodeId: dailyEpisodeId,
                            ConversationId: conversationId,
                            Kind: MemorySourceKind.AssistantChat,
                            Trust: MemoryTrustLevel.OwnerDirect,
                            Title: $"Chat with {agentName} ({now:yyyy-MM-dd})",
                            StartedAt: now,
                            EndedAt: now,
                            Participants: [ownerName, agentName],
                            Chunks: [.. chunks]),
                        ct))
                    .ConfigureAwait(true);
            }
        }
    }

    private string ResolveActiveMemoryScope()
        => MemoryScopes.IsValid(Id.Key) ? Id.Key : IMemory.DefaultKey;

    private async Task<T?> TrySafeAsync<T>(Func<Task<T>> action)
    {
        try
        {
            return await action().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "BrainMemoryNeuron sub-read skipped.");
            return default;
        }
    }

    private async Task TrySafeVoidAsync(Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "BrainMemoryNeuron sub-write skipped.");
        }
    }
}
