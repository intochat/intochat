using IntoChat.OS.Modules.AI.Memory;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Settings.Sections;

internal static class AppsMemoryLoader
{
    internal static (SettingsAppState Next, SettingsActionResult Outcome) MemoryUnavailable(SettingsAppState state)
    {
        const string msg = "Memory service is unavailable in this host.";
        return (state with { Apps = state.Apps with { Error = msg, MemoryAvailable = false } }, new SettingsActionResult(msg));
    }

    internal static async Task<AppsSettingsState> LoadMemoryAsync(SettingsTurn turn, AppsSettingsState basis)
    {
        if (turn.OptionalNeuron<IMemory>(IMemory.DefaultKey) is not { } memory)
        {
            return basis with { MemoryAvailable = false, MemoryItems = [], MemoryScopes = [] };
        }

        try
        {
            var snapshot = await memory.Read();
            var rules = await memory.ListRules();
            var facts = await memory.ListFacts();
            var items = new List<MemoryEntryView>(rules.Length + facts.Length + snapshot.Episodes.Length);
            var scopes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            PopulateCoreItems(items, scopes, snapshot, rules, facts);
            await AppendPersonalMemoriesAsync(turn, basis.MemoryQuery.Trim(), items, scopes);
            var ordered = await RankItemsAsync(memory, items, basis.MemoryQuery.Trim());
            return basis with { MemoryAvailable = true, MemoryItems = ordered, MemoryScopes = [.. scopes.OrderBy(static s => s, StringComparer.OrdinalIgnoreCase)] };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            turn.Log.LogWarning(ex, "Loading memory snapshot failed.");
            return basis with { MemoryAvailable = false, Error = ex.Message };
        }
    }

    private static void PopulateCoreItems(
        List<MemoryEntryView> items, HashSet<string> scopes, MemorySnapshot snapshot, MemoryNote[] rules, MemoryFact[] facts)
    {
        foreach (var n in rules)
        {
            if (!string.IsNullOrWhiteSpace(n.Scope)) { scopes.Add(n.Scope); }
            items.Add(new(n.Id, n.Kind, n.Scope, n.Trust.ToString(), n.Subject, n.Body, n.Importance, n.RecordedAt));
        }
        foreach (var f in facts) { items.Add(new(f.Id, "fact", "facts", MemoryTrust.Owner.ToString(), f.Subject, f.Text, f.Importance, f.RecordedAt)); }
        foreach (var e in snapshot.Episodes) { items.Add(new(e.Id, "episode", "episodes", MemoryTrust.Agent.ToString(), e.Agent, e.Summary, e.Importance, e.RecordedAt, e.Agent)); }
    }

    private static async Task AppendPersonalMemoriesAsync(SettingsTurn turn, string queryText, List<MemoryEntryView> items, HashSet<string> scopes)
    {
        if (turn.OptionalNeuron<IPersonalMemory>(IPersonalMemory.DefaultKey) is not { } pm) { return; }
        try
        {
            var seen = items.Select(static i => i.Id).ToHashSet(StringComparer.Ordinal);
            if (queryText.Length == 0)
            {
                foreach (var h in await pm.ListEntries(take: 64))
                {
                    if (!seen.Add(h.MemoryId)) { continue; }
                    var kind = h.Kind.ToString().ToLowerInvariant();
                    scopes.Add($"personal:{kind}");
                    var trust = h.Trust is MemoryTrustLevel.OwnerDirect or MemoryTrustLevel.OwnerRule ? MemoryTrust.Owner : MemoryTrust.Agent;
                    items.Add(new(h.MemoryId, "episode", $"personal:{kind}", trust.ToString(), h.Title, h.Summary, h.Importance, h.OccurredAt, kind));
                }
            }

            foreach (var hit in await pm.Search(new PersonalMemorySearchRequest(Query: queryText, Limit: 24)))
            {
                var id = !string.IsNullOrWhiteSpace(hit.MemoryId) ? hit.MemoryId! : hit.Id;
                if (!seen.Add(id)) { continue; }
                scopes.Add($"personal:{hit.Kind}");
                items.Add(new(id, "episode", $"personal:{hit.Kind}", MemoryTrust.Agent.ToString(), hit.Title, hit.Snippet, 7, hit.OccurredAt ?? DateTimeOffset.UnixEpoch, hit.Kind));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogWarning(ex, "Loading personal Qdrant/RelateDB memories skipped."); }
    }

    private static async Task<MemoryEntryView[]> RankItemsAsync(IMemory memory, List<MemoryEntryView> items, string query)
    {
        if (query.Length == 0)
        {
            return [.. items.OrderByDescending(static i => i.Importance).ThenByDescending(static i => i.RecordedAt)];
        }

        var recalled = await memory.Recall(query, limit: 24);
        var rank = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < recalled.Length; i++) { rank.TryAdd(recalled[i].Id, i); }
        return
        [
            .. items.Where(i => rank.ContainsKey(i.Id)
                    || i.Subject.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || i.Text.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || i.Scope.Contains(query, StringComparison.OrdinalIgnoreCase))
                .OrderBy(i => rank.TryGetValue(i.Id, out var r) ? r : int.MaxValue)
                .ThenByDescending(static i => i.Importance)
                .ThenByDescending(static i => i.RecordedAt),
        ];
    }
}
