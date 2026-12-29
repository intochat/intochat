using System.Text;
using IntoChat.Sdk.Memory;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Cas;
using IntoChat.Software.Memory.Contracts;
using IntoChat.Telemetry;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Orleans.Runtime;

namespace IntoChat.Software.Memory.Internal;

[GrainType(IMemory.TypeName)]
internal sealed class BrainMemory(
    [PersistentState("memory-ledger", "brain-state")] IPersistentState<MemoryLedgerState> state,
    IMemoryGraph graph,
    IVectorIndex vectors,
    IOptions<MemoryOptions> options,
    IStorageMounts? storageMounts = null,
    IFastCdcInformationStore? cas = null,
    IEmbeddingGenerator<string, Embedding<float>>? embedder = null) : Neuron<MemoryLedgerState>(state), IMemory
{
    public async Task<string> RememberAsync(MemoryDraft draft, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        VerbatimGroundingGate.Validate(draft, options.Value.RequireVerbatimGrounding);

        var now = Clock.GetUtcNow();
        var memoryId = $"mem-{Guid.NewGuid():N}";
        var refs = draft.GroundingRefs ?? [];
        string? supersedesId = null;

        if (refs.Length > 0 && State.LatestByUri.TryGetValue(refs[0].Uri.Value, out var existingId))
        {
            supersedesId = existingId;
        }

        var record = new MemoryRecord(
            memoryId,
            draft.Scope,
            draft.Kind,
            draft.Title,
            draft.Body,
            refs,
            draft.VerbatimQuote,
            draft.Importance,
            now,
            supersedesId);

        State.Entries[memoryId] = record;
        foreach (var r in refs)
        {
            State.LatestByUri[r.Uri.Value] = memoryId;
        }

        await Save(State, []);

        var scopeKey = ToScopeKey(draft.Scope);
        await graph.UpsertZettelAsync(
            new ZettelNode(memoryId, scopeKey, draft.Kind, draft.Title, draft.Body, refs, now),
            ct);

        if (supersedesId is not null)
        {
            await graph.LinkSupersedesAsync(memoryId, supersedesId, ct);
        }

        var vector = await EmbedAsync($"{draft.Title} {draft.Body}", ct);
        await vectors.UpsertPointerAsync(memoryId, vector, scopeKey, ct);

        return memoryId;
    }

    public async Task<bool> ForgetAsync(string memoryId, CancellationToken ct = default)
    {
        if (!State.Entries.Remove(memoryId))
        {
            return false;
        }

        await Save(State, []);
        await vectors.DeleteAsync(memoryId, ct);
        IntoChatTelemetry.MemoryForgets.Add(1);
        return true;
    }

    public async Task<MemoryHit[]> SearchAsync(MemoryQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        IntoChatTelemetry.MemoryRecalls.Add(1);
        var allowedScopes = GetAllowedScopeKeys(query.Scope);
        var queryVec = await EmbedAsync(query.Text, ct);
        var pointerHits = await vectors.SearchAsync(queryVec, allowedScopes, query.Limit * 2, ct);

        var results = new List<MemoryHit>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var hit in pointerHits)
        {
            if (State.Entries.TryGetValue(hit.MemoryId, out var record)
                && CanCallerRead(query.Scope, record.Scope)
                && (string.IsNullOrWhiteSpace(query.Kind) || string.Equals(record.Kind, query.Kind, StringComparison.OrdinalIgnoreCase))
                && seen.Add(record.MemoryId))
            {
                results.Add(ToHit(record, hit.Score));
            }
        }

        // Lexical fallback for exact substring matches within authorized scopes
        if (!string.IsNullOrWhiteSpace(query.Text))
        {
            foreach (var record in State.Entries.Values)
            {
                if (!seen.Contains(record.MemoryId)
                    && CanCallerRead(query.Scope, record.Scope)
                    && (string.IsNullOrWhiteSpace(query.Kind) || string.Equals(record.Kind, query.Kind, StringComparison.OrdinalIgnoreCase))
                    && (record.Title.Contains(query.Text, StringComparison.OrdinalIgnoreCase)
                        || record.Summary.Contains(query.Text, StringComparison.OrdinalIgnoreCase)))
                {
                    seen.Add(record.MemoryId);
                    results.Add(ToHit(record, 0.5));
                }
            }
        }

        return results
            .OrderByDescending(h => h.Score)
            .Take(Math.Max(1, query.Limit))
            .ToArray();
    }

    public async Task<MemoryHit[]> ExpandNeighborsAsync(string memoryId, MemoryScope callerScope, int kHops = 2, CancellationToken ct = default)
    {
        var neighborIds = await graph.ExpandNeighborIdsAsync(memoryId, kHops, ct);
        var hits = new List<MemoryHit>();
        foreach (var id in neighborIds)
        {
            if (State.Entries.TryGetValue(id, out var record) && CanCallerRead(callerScope, record.Scope))
            {
                hits.Add(ToHit(record, 1.0));
            }
        }

        return hits.ToArray();
    }

    public async Task<string?> ReadGroundedSourceAsync(string memoryId, MemoryScope callerScope, CancellationToken ct = default)
    {
        if (!State.Entries.TryGetValue(memoryId, out var item) || !CanCallerRead(callerScope, item.Scope))
        {
            return null;
        }

        if (item.GroundingRefs is not [var primary, ..])
        {
            return item.VerbatimQuote;
        }

        if (primary.ContentCid is { } cid && cas is not null)
        {
            var blob = await cas.ReadAllAsync(cid, ct);
            if (blob is not null)
            {
                return Encoding.UTF8.GetString(blob);
            }
        }

        if (storageMounts is not null)
        {
            var mounts = await storageMounts.ListAsync(Id.Brain, ct);
            var uriText = primary.Uri.Value;
            var mount = mounts.FirstOrDefault(m =>
                uriText.StartsWith($"storage://{m.Label}/", StringComparison.OrdinalIgnoreCase)
                || uriText.StartsWith(m.ConnectionKey, StringComparison.OrdinalIgnoreCase))
                ?? mounts.FirstOrDefault();

            if (mount is not null)
            {
                var content = await mount.Storage.Read(primary.Uri.ItemId, primary.ByteSpan, ct);
                return Encoding.UTF8.GetString(content.Bytes.Span);
            }
        }

        return item.VerbatimQuote;
    }

    public async Task<MemoryContext> GetContextAsync(string query, MemoryScope scope, int limit = 8, CancellationToken ct = default)
    {
        var supersededIds = State.Entries.Values
            .Where(static e => !string.IsNullOrWhiteSpace(e.SupersedesMemoryId))
            .Select(static e => e.SupersedesMemoryId!)
            .ToHashSet(StringComparer.Ordinal);

        var rules = State.Entries.Values
            .Where(e => !supersededIds.Contains(e.MemoryId)
                && CanCallerRead(scope, e.Scope)
                && string.Equals(e.Kind, "rule", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(e => e.Importance)
            .Select(e => e.Summary)
            .ToArray();

        var preferences = State.Entries.Values
            .Where(e => !supersededIds.Contains(e.MemoryId)
                && CanCallerRead(scope, e.Scope)
                && string.Equals(e.Kind, "preference", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(e => e.Importance)
            .Select(e => e.Summary)
            .ToArray();

        var hits = await SearchAsync(new MemoryQuery(query, scope, limit), ct);
        var sb = new StringBuilder();
        if (rules.Length > 0)
        {
            sb.AppendLine("Standing rules:");
            foreach (var rule in rules)
            {
                sb.AppendLine("- " + rule);
            }
        }

        if (preferences.Length > 0)
        {
            sb.AppendLine("Preferences:");
            foreach (var pref in preferences)
            {
                sb.AppendLine("- " + pref);
            }
        }

        return new MemoryContext(rules, preferences, hits, sb.ToString());
    }

    public Task<string> RememberPreferenceAsync(
        string key,
        string title,
        string value,
        MemoryScope? scope = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        var normalizedKey = key.Trim().ToLowerInvariant();
        var uri = new StorageUri($"settings://{normalizedKey}");
        var grounding = new StorageRef(uri, null);
        return RememberAsync(
            new MemoryDraft(
                scope ?? MemoryScope.Brain,
                Kind: "preference",
                Title: title.Trim(),
                Body: value.Trim(),
                GroundingRefs: [grounding],
                VerbatimQuote: value.Trim(),
                Importance: 10),
            ct);
    }

    public async Task<MemoryTurnPack> AssembleTurnPackAsync(string query, MemoryScope scope, int limit = 8, CancellationToken ct = default)
    {
        var ctx = await GetContextAsync(query, scope, limit, ct);
        return new MemoryTurnPack(ctx.Rules, ctx.Preferences, ctx.Memories, ctx.PromptBlock);
    }

    public async Task OnUserSettingsChanged(IntoChat.Sdk.Settings.UserSettingsChanged signal, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (!string.IsNullOrWhiteSpace(signal.PreviousAssistantName)
            && !string.Equals(signal.PreviousAssistantName, signal.AssistantName, StringComparison.Ordinal))
        {
            await RememberPreferenceAsync(
                "assistant-name",
                "Assistant Name",
                $"The user renamed the assistant from '{signal.PreviousAssistantName}' to '{signal.AssistantName}'.",
                MemoryScope.Brain,
                ct);
        }

        if (!string.IsNullOrWhiteSpace(signal.PreviousDisplayName)
            && !string.Equals(signal.PreviousDisplayName, signal.DisplayName, StringComparison.Ordinal))
        {
            await RememberPreferenceAsync(
                "user-display-name",
                "User Name",
                $"The user changed their display name from '{signal.PreviousDisplayName}' to '{signal.DisplayName}'.",
                MemoryScope.Brain,
                ct);
        }
    }

    public async Task OnEpisodeCaptured(EpisodeCaptured signal, CancellationToken ct = default)
    {
        await RememberAsync(
            new MemoryDraft(
                signal.Scope,
                "episode",
                signal.Title,
                signal.VerbatimExcerpt,
                signal.GroundingRefs,
                signal.VerbatimExcerpt),
            ct);
    }

    public async Task OnStorageItemChanged(StorageItemChanged signal, CancellationToken ct = default)
    {
        if (!State.LatestByUri.TryGetValue(signal.Uri.Value, out var existingId)
            || !State.Entries.TryGetValue(existingId, out var previous))
        {
            return;
        }

        var updatedRef = new StorageRef(signal.Uri, signal.NewCid);
        await RememberAsync(
            new MemoryDraft(
                previous.Scope,
                previous.Kind,
                previous.Title,
                previous.Summary,
                [updatedRef],
                previous.VerbatimQuote,
                previous.Importance),
            ct);
    }

    private static bool CanCallerRead(MemoryScope caller, MemoryScope target)
    {
        if (caller == target)
        {
            return true;
        }

        if (caller.Kind is MemoryScope.Variant.Space or MemoryScope.Variant.App or MemoryScope.Variant.Pack)
        {
            return false;
        }

        return caller.MayRead(target);
    }

    private static string[] GetAllowedScopeKeys(MemoryScope caller)
    {
        if (caller.Kind is MemoryScope.Variant.Space or MemoryScope.Variant.App or MemoryScope.Variant.Pack)
        {
            return [ToScopeKey(caller)];
        }

        return caller.ReadLattice().Select(ToScopeKey).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static string ToScopeKey(MemoryScope scope)
        => scope == MemoryScope.Brain ? "owner" : scope.ToString();

    private async Task<float[]> EmbedAsync(string text, CancellationToken ct)
    {
        if (embedder is not null && !string.IsNullOrWhiteSpace(text))
        {
            var embedding = await embedder.GenerateVectorAsync(text, cancellationToken: ct);
            return PgVectorHybridStore.NormalizeTo256(embedding.Span);
        }

        return PgVectorHybridStore.EmbedDeterministic256(text);
    }

    private static MemoryHit ToHit(MemoryRecord record, double score)
        => new(
            record.MemoryId,
            ToScopeKey(record.Scope),
            record.Kind,
            record.Title,
            record.Summary,
            score,
            record.GroundingRefs,
            record.OccurredAt);
}
