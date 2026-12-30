using IntoChat.Software.Memory.Contracts;
using System.Text;
using IntoChat.Sdk.Memory;
using IntoChat.Sdk.Storage.Cas;
using IntoChat.Sdk.Storage;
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
    private const double LexicalFallbackScore = 0.5;

    private bool _indexInitialized;
    private readonly Dictionary<string, int> _supersededCounts = new(StringComparer.Ordinal);
    private readonly List<MemoryRecord> _activeRules = [];
    private readonly List<MemoryRecord> _activePreferences = [];
    private readonly Dictionary<string, HashSet<string>> _tokenIndex = new(StringComparer.OrdinalIgnoreCase);

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        RebuildIndexes();
    }

    public async Task<string> RememberAsync(MemoryDraft draft, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        VerbatimGroundingGate.Validate(draft, options.Value.RequireVerbatimGrounding);
        EnsureIndexInitialized();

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

        IndexRecordAdded(record);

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
        EnsureIndexInitialized();
        if (!State.Entries.Remove(memoryId, out var removed))
        {
            return false;
        }

        IndexRecordRemoved(removed);

        await Save(State, []);
        await vectors.DeleteAsync(memoryId, ct);
        IntoChatTelemetry.MemoryForgets.Add(1);
        return true;
    }

    public async Task<MemoryHit[]> SearchAsync(MemoryQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        EnsureIndexInitialized();
        IntoChatTelemetry.MemoryRecalls.Add(1);
        var takeLimit = Math.Max(1, query.Limit);
        var allowedScopes = GetAllowedScopeKeys(query.Scope);
        var queryVec = await EmbedAsync(query.Text, ct);
        var pointerHits = await vectors.SearchAsync(queryVec, allowedScopes, query.Limit * 2, ct);

        var results = new List<MemoryHit>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var highScoringVectorHits = 0;

        foreach (var hit in pointerHits)
        {
            if (State.Entries.TryGetValue(hit.MemoryId, out var record)
                && CanCallerRead(query.Scope, record.Scope)
                && (string.IsNullOrWhiteSpace(query.Kind) || string.Equals(record.Kind, query.Kind, StringComparison.OrdinalIgnoreCase))
                && seen.Add(record.MemoryId))
            {
                results.Add(ToHit(record, hit.Score));
                if (hit.Score > LexicalFallbackScore)
                {
                    highScoringVectorHits++;
                }
            }
        }

        // Lexical fallback for exact substring matches within authorized scopes.
        // Skipped when vector search already yields at least `limit` hits above the lexical score (0.5).
        if (!string.IsNullOrWhiteSpace(query.Text) && highScoringVectorHits < takeLimit)
        {
            RunLexicalFallback(query, takeLimit, highScoringVectorHits, seen, results);
        }

        return results
            .OrderByDescending(h => h.Score)
            .Take(takeLimit)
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
        EnsureIndexInitialized();

        var rules = CollectAuthorizedSummaries(_activeRules, scope);
        var preferences = CollectAuthorizedSummaries(_activePreferences, scope);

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

    private void EnsureIndexInitialized()
    {
        if (!_indexInitialized)
        {
            RebuildIndexes();
        }
    }

    private void RebuildIndexes()
    {
        _supersededCounts.Clear();
        _activeRules.Clear();
        _activePreferences.Clear();
        _tokenIndex.Clear();

        foreach (var record in State.Entries.Values)
        {
            if (!string.IsNullOrWhiteSpace(record.SupersedesMemoryId))
            {
                IncrementSupersessionCount(record.SupersedesMemoryId);
            }

            if (IsRule(record.Kind))
            {
                _activeRules.Add(record);
            }
            else if (IsPreference(record.Kind))
            {
                _activePreferences.Add(record);
            }

            AddRecordTokens(record);
        }

        if (_supersededCounts.Count > 0)
        {
            _activeRules.RemoveAll(r => _supersededCounts.ContainsKey(r.MemoryId));
            _activePreferences.RemoveAll(p => _supersededCounts.ContainsKey(p.MemoryId));
        }

        _activeRules.Sort(CompareByImportanceDescending);
        _activePreferences.Sort(CompareByImportanceDescending);
        _indexInitialized = true;
    }

    private void IndexRecordAdded(MemoryRecord record)
    {
        if (!string.IsNullOrWhiteSpace(record.SupersedesMemoryId))
        {
            var targetId = record.SupersedesMemoryId;
            if (IncrementSupersessionCount(targetId) == 1
                && State.Entries.TryGetValue(targetId, out var superseded))
            {
                RemoveFromActiveLists(superseded);
            }
        }

        if (!_supersededCounts.ContainsKey(record.MemoryId))
        {
            AddToActiveLists(record);
        }

        AddRecordTokens(record);
    }

    private void IndexRecordRemoved(MemoryRecord record)
    {
        RemoveFromActiveLists(record);
        RemoveRecordTokens(record);

        if (!string.IsNullOrWhiteSpace(record.SupersedesMemoryId))
        {
            var targetId = record.SupersedesMemoryId;
            if (DecrementSupersessionCount(targetId) == 0
                && State.Entries.TryGetValue(targetId, out var restored))
            {
                AddToActiveLists(restored);
            }
        }
    }

    private int IncrementSupersessionCount(string memoryId)
    {
        if (_supersededCounts.TryGetValue(memoryId, out var count))
        {
            count++;
            _supersededCounts[memoryId] = count;
            return count;
        }

        _supersededCounts[memoryId] = 1;
        return 1;
    }

    private int DecrementSupersessionCount(string memoryId)
    {
        if (!_supersededCounts.TryGetValue(memoryId, out var count))
        {
            return -1;
        }

        count--;
        if (count <= 0)
        {
            _supersededCounts.Remove(memoryId);
            return 0;
        }

        _supersededCounts[memoryId] = count;
        return count;
    }

    private void AddToActiveLists(MemoryRecord record)
    {
        if (IsRule(record.Kind))
        {
            InsertSortedByImportance(_activeRules, record);
        }
        else if (IsPreference(record.Kind))
        {
            InsertSortedByImportance(_activePreferences, record);
        }
    }

    private void RemoveFromActiveLists(MemoryRecord record)
    {
        if (IsRule(record.Kind))
        {
            RemoveByMemoryId(_activeRules, record.MemoryId);
        }
        else if (IsPreference(record.Kind))
        {
            RemoveByMemoryId(_activePreferences, record.MemoryId);
        }
    }

    private static string[] CollectAuthorizedSummaries(List<MemoryRecord> index, MemoryScope scope)
    {
        if (index.Count == 0)
        {
            return [];
        }

        var summaries = new List<string>(index.Count);
        for (var i = 0; i < index.Count; i++)
        {
            var record = index[i];
            if (CanCallerRead(scope, record.Scope))
            {
                summaries.Add(record.Summary);
            }
        }

        return summaries.Count == 0 ? [] : summaries.ToArray();
    }

    private static bool IsRule(string kind)
        => string.Equals(kind, "rule", StringComparison.OrdinalIgnoreCase);

    private static bool IsPreference(string kind)
        => string.Equals(kind, "preference", StringComparison.OrdinalIgnoreCase);

    private static int CompareByImportanceDescending(MemoryRecord left, MemoryRecord right)
        => right.Importance.CompareTo(left.Importance);

    private static void InsertSortedByImportance(List<MemoryRecord> list, MemoryRecord record)
    {
        var lo = 0;
        var hi = list.Count;
        while (lo < hi)
        {
            var mid = lo + ((hi - lo) / 2);
            if (list[mid].Importance >= record.Importance)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }

        list.Insert(lo, record);
    }

    private static void RemoveByMemoryId(List<MemoryRecord> list, string memoryId)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i].MemoryId, memoryId, StringComparison.Ordinal))
            {
                list.RemoveAt(i);
                return;
            }
        }
    }

    private void AddRecordTokens(MemoryRecord record)
    {
        AddTextTokens(record.Title, record.MemoryId);
        AddTextTokens(record.Summary, record.MemoryId);
    }

    private void RemoveRecordTokens(MemoryRecord record)
    {
        RemoveTextTokens(record.Title, record.MemoryId);
        RemoveTextTokens(record.Summary, record.MemoryId);
    }

    private void AddTextTokens(string text, string memoryId)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var i = 0;
        while (i < text.Length)
        {
            while (i < text.Length && !char.IsLetterOrDigit(text[i]))
            {
                i++;
            }

            var start = i;
            while (i < text.Length && char.IsLetterOrDigit(text[i]))
            {
                i++;
            }

            if (i > start)
            {
                var token = text[start..i];
                if (!_tokenIndex.TryGetValue(token, out var ids))
                {
                    ids = new HashSet<string>(StringComparer.Ordinal);
                    _tokenIndex[token] = ids;
                }

                ids.Add(memoryId);
            }
        }
    }

    private void RemoveTextTokens(string text, string memoryId)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var i = 0;
        while (i < text.Length)
        {
            while (i < text.Length && !char.IsLetterOrDigit(text[i]))
            {
                i++;
            }

            var start = i;
            while (i < text.Length && char.IsLetterOrDigit(text[i]))
            {
                i++;
            }

            if (i > start)
            {
                var token = text[start..i];
                if (_tokenIndex.TryGetValue(token, out var ids))
                {
                    ids.Remove(memoryId);
                    if (ids.Count == 0)
                    {
                        _tokenIndex.Remove(token);
                    }
                }
            }
        }
    }

    private void RunLexicalFallback(
        MemoryQuery query,
        int takeLimit,
        int highScoringVectorHits,
        HashSet<string> seen,
        List<MemoryHit> results)
    {
        var filledSlots = highScoringVectorHits;
        ExtractQueryTokens(query.Text, out var allTokens, out var boundedTokens);

        // 1. Exact token intersection via in-memory inverted index
        if (allTokens.Count > 0 && TryGetPostingLists(allTokens, out var smallest, out var others))
        {
            CollectMatchingCandidates(smallest, others, query, takeLimit, seen, results, ref filledSlots);
            if (filledSlots >= takeLimit)
            {
                return;
            }
        }

        // 2. If query contains bounded (interior) tokens, any substring match must contain all of them exactly
        if (boundedTokens.Count > 0)
        {
            if (TryGetPostingLists(boundedTokens, out var boundedSmallest, out var boundedOthers))
            {
                CollectMatchingCandidates(boundedSmallest, boundedOthers, query, takeLimit, seen, results, ref filledSlots);
            }

            return;
        }

        // 3. Partial-word substring fallback: narrow via token keys containing the longest query token
        if (allTokens.Count > 0)
        {
            var anchorToken = allTokens[0];
            for (var i = 1; i < allTokens.Count; i++)
            {
                if (allTokens[i].Length > anchorToken.Length)
                {
                    anchorToken = allTokens[i];
                }
            }

            foreach (var (token, ids) in _tokenIndex)
            {
                if (!token.Contains(anchorToken, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (var id in ids)
                {
                    if (TryAddLexicalHit(id, query, seen, results, ref filledSlots) && filledSlots >= takeLimit)
                    {
                        return;
                    }
                }
            }

            return;
        }

        // 4. Pure non-token substring query (e.g. punctuation only): bounded scan stopping at takeLimit matches
        foreach (var record in State.Entries.Values)
        {
            if (TryAddLexicalHit(record, query, seen, results, ref filledSlots) && filledSlots >= takeLimit)
            {
                return;
            }
        }
    }

    private bool TryGetPostingLists(
        List<string> tokens,
        out HashSet<string> smallest,
        out List<HashSet<string>>? others)
    {
        smallest = null!;
        others = null;

        for (var i = 0; i < tokens.Count; i++)
        {
            if (!_tokenIndex.TryGetValue(tokens[i], out var ids) || ids.Count == 0)
            {
                smallest = null!;
                others = null;
                return false;
            }

            if (smallest is null)
            {
                smallest = ids;
            }
            else if (ids.Count < smallest.Count)
            {
                others ??= [];
                others.Add(smallest);
                smallest = ids;
            }
            else
            {
                others ??= [];
                others.Add(ids);
            }
        }

        return smallest is not null;
    }

    private void CollectMatchingCandidates(
        HashSet<string> smallest,
        List<HashSet<string>>? others,
        MemoryQuery query,
        int takeLimit,
        HashSet<string> seen,
        List<MemoryHit> results,
        ref int filledSlots)
    {
        foreach (var id in smallest)
        {
            if (others is not null)
            {
                var presentInAll = true;
                for (var i = 0; i < others.Count; i++)
                {
                    if (!others[i].Contains(id))
                    {
                        presentInAll = false;
                        break;
                    }
                }

                if (!presentInAll)
                {
                    continue;
                }
            }

            if (TryAddLexicalHit(id, query, seen, results, ref filledSlots) && filledSlots >= takeLimit)
            {
                return;
            }
        }
    }

    private bool TryAddLexicalHit(
        string memoryId,
        MemoryQuery query,
        HashSet<string> seen,
        List<MemoryHit> results,
        ref int filledSlots)
    {
        if (seen.Contains(memoryId) || !State.Entries.TryGetValue(memoryId, out var record))
        {
            return false;
        }

        return TryAddLexicalHit(record, query, seen, results, ref filledSlots);
    }

    private static bool TryAddLexicalHit(
        MemoryRecord record,
        MemoryQuery query,
        HashSet<string> seen,
        List<MemoryHit> results,
        ref int filledSlots)
    {
        if (seen.Contains(record.MemoryId)
            || !CanCallerRead(query.Scope, record.Scope)
            || (!string.IsNullOrWhiteSpace(query.Kind) && !string.Equals(record.Kind, query.Kind, StringComparison.OrdinalIgnoreCase))
            || (!record.Title.Contains(query.Text, StringComparison.OrdinalIgnoreCase)
                && !record.Summary.Contains(query.Text, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        seen.Add(record.MemoryId);
        results.Add(ToHit(record, LexicalFallbackScore));
        filledSlots++;
        return true;
    }

    private static void ExtractQueryTokens(string text, out List<string> allTokens, out List<string> boundedTokens)
    {
        allTokens = [];
        boundedTokens = [];
        var seenAll = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenBounded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var i = 0;
        while (i < text.Length)
        {
            while (i < text.Length && !char.IsLetterOrDigit(text[i]))
            {
                i++;
            }

            var start = i;
            while (i < text.Length && char.IsLetterOrDigit(text[i]))
            {
                i++;
            }

            if (i > start)
            {
                var token = text[start..i];
                if (seenAll.Add(token))
                {
                    allTokens.Add(token);
                }

                if (start > 0 && i < text.Length && seenBounded.Add(token))
                {
                    boundedTokens.Add(token);
                }
            }
        }
    }
}
