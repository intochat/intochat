using System.Globalization;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using Microsoft.Extensions.Logging;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings.Sections;


/// <summary>The memory CRUD collaborator of the Apps settings domain.</summary>
internal static class AppsMemoryDomain
{
    public static async Task<SettingsAppState> MemorySearchAsync(SettingsTurn turn, SettingsAppState state, string? query)
    {
        var nextApps = await LoadMemoryAsync(turn, state.Apps with { MemoryQuery = query?.Trim() ?? "", MemoryNotice = null, Error = null });
        return state with { Apps = nextApps };
    }

    public static async Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemorySaveRuleAsync(
        SettingsTurn turn, SettingsAppState state, SettingsMemorySaveRule req)
    {
        if (Decision.Check("memory-save-rule", SettingsRules.MemorySubjectRequiredRule(req.Subject), SettingsRules.MemoryTextRequiredRule(req.RuleText)) is { } refused)
        {
            return (state with { Apps = state.Apps with { Error = string.Join(" ", refused.Rejection.Messages) } }, SettingsActionResult.Refused(refused.Rejection));
        }
        if (turn.OptionalNeuron<IMemory>(IMemory.DefaultKey) is not { } memory) { return MemoryUnavailable(state); }

        var subject = req.Subject.Trim();
        var ruleText = req.RuleText.Trim();
        var scope = string.IsNullOrWhiteSpace(req.Scope) ? "owner" : req.Scope.Trim();
        if (!string.IsNullOrWhiteSpace(req.ReplaceId))
        {
            var existing = (state.Apps.MemoryItems ?? []).FirstOrDefault(i => string.Equals(i.Id, req.ReplaceId, StringComparison.Ordinal));
            if (existing is not null
                && (!string.Equals(existing.Subject, subject, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(existing.Scope, scope, StringComparison.OrdinalIgnoreCase)))
            {
                await memory.Delete(existing.Id);
            }
        }

        await memory.RememberRule(subject, ruleText, scope, Math.Clamp(req.Importance, 1, 10));
        var nextApps = await LoadMemoryAsync(turn, state.Apps with { MemoryEditingId = null, Error = null, MemoryNotice = $"Saved rule '{subject}' under scope '{scope}'." });
        return (state with { Apps = nextApps }, new SettingsActionResult(nextApps.MemoryNotice!));
    }

    public static async Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemorySaveFactAsync(
        SettingsTurn turn, SettingsAppState state, SettingsMemorySaveFact req)
    {
        if (Decision.Check("memory-save-fact", SettingsRules.MemorySubjectRequiredRule(req.Subject), SettingsRules.MemoryTextRequiredRule(req.Text)) is { } refused)
        {
            return (state with { Apps = state.Apps with { Error = string.Join(" ", refused.Rejection.Messages) } }, SettingsActionResult.Refused(refused.Rejection));
        }
        if (turn.OptionalNeuron<IMemory>(IMemory.DefaultKey) is not { } memory) { return MemoryUnavailable(state); }

        var subject = req.Subject.Trim();
        if (!string.IsNullOrWhiteSpace(req.ReplaceId)) { await memory.Delete(req.ReplaceId.Trim()); }
        await memory.RememberFact(subject, req.Text.Trim(), Math.Clamp(req.Importance, 1, 10));
        var nextApps = await LoadMemoryAsync(turn, state.Apps with { MemoryEditingId = null, Error = null, MemoryNotice = $"Saved fact '{subject}'." });
        return (state with { Apps = nextApps }, new SettingsActionResult(nextApps.MemoryNotice!));
    }

    public static async Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemoryDeleteAsync(
        SettingsTurn turn, SettingsAppState state, SettingsMemoryDelete req)
    {
        var itemId = req.ItemId?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(itemId)) { return (state, new SettingsActionResult("Specify a memory item id to delete.")); }
        if (turn.OptionalNeuron<IMemory>(IMemory.DefaultKey) is not { } memory) { return MemoryUnavailable(state); }

        var existing = (state.Apps.MemoryItems ?? []).FirstOrDefault(i => string.Equals(i.Id, itemId, StringComparison.Ordinal));
        var deleted = await memory.Delete(itemId);
        if (turn.OptionalNeuron<IPersonalMemory>(IPersonalMemory.DefaultKey) is { } personalMemory)
        {
            if (await personalMemory.ForgetEntry(itemId))
            {
                deleted = true;
            }
        }
        if (!deleted)
        {
            var notFound = $"Memory item '{itemId}' was not found.";
            return (state with { Apps = state.Apps with { MemoryNotice = notFound, Error = null } }, new SettingsActionResult(notFound));
        }

        var undo = existing is null ? null : new MemoryUndoEntry(existing.Id, existing.Kind, existing.Scope, existing.Subject, existing.Text, existing.Importance, existing.Agent);
        var nextApps = await LoadMemoryAsync(turn, state.Apps with
        {
            MemoryEditingId = string.Equals(state.Apps.MemoryEditingId, itemId, StringComparison.Ordinal) ? null : state.Apps.MemoryEditingId,
            MemoryUndo = undo,
            Error = null,
            MemoryNotice = existing is null ? "Deleted memory item." : $"Deleted '{existing.Subject}'.",
        });
        return (state with { Apps = nextApps }, new SettingsActionResult(nextApps.MemoryNotice!));
    }

    public static async Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemoryUndoDeleteAsync(SettingsTurn turn, SettingsAppState state)
    {
        if (state.Apps.MemoryUndo is not { } undo) { return (state, new SettingsActionResult("Nothing to undo.")); }
        if (turn.OptionalNeuron<IMemory>(IMemory.DefaultKey) is not { } memory) { return MemoryUnavailable(state); }

        if (string.Equals(undo.Kind, "fact", StringComparison.OrdinalIgnoreCase)) { await memory.RememberFact(undo.Subject, undo.Text, undo.Importance); }
        else if (string.Equals(undo.Kind, "episode", StringComparison.OrdinalIgnoreCase)) { await memory.CaptureEpisode(string.IsNullOrWhiteSpace(undo.Agent) ? "owner" : undo.Agent, undo.Text, undo.Importance); }
        else { await memory.RememberRule(undo.Subject, undo.Text, string.IsNullOrWhiteSpace(undo.Scope) ? "owner" : undo.Scope, undo.Importance); }

        var nextApps = await LoadMemoryAsync(turn, state.Apps with { MemoryUndo = null, Error = null, MemoryNotice = $"Restored '{undo.Subject}'." });
        return (state with { Apps = nextApps }, new SettingsActionResult(nextApps.MemoryNotice!));
    }

    public static async Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemoryExportAsync(SettingsTurn turn, SettingsAppState state)
    {
        if (turn.OptionalNeuron<IMemory>(IMemory.DefaultKey) is not { } memory) { return MemoryUnavailable(state); }
        var snapshot = await memory.Export();
        MemoryCatalogHeader[] grainEntries = [];
        if (turn.OptionalNeuron<IPersonalMemory>(IPersonalMemory.DefaultKey) is { } personalMemory)
        {
            try { grainEntries = await personalMemory.ListEntries(take: 1_000); }
            catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogWarning(ex, "Exporting per-memory grain catalog skipped."); }
        }
        var json = grainEntries.Length == 0
            ? JsonSerializer.Serialize(snapshot, SettingsMemoryJson.Default.MemorySnapshot)
            : JsonSerializer.Serialize(
                new FullMemoryExportBundle(snapshot.Revision, snapshot.Notes, snapshot.Facts, snapshot.Episodes, snapshot.Edges, grainEntries),
                SettingsMemoryJson.Default.FullMemoryExportBundle);
        var notice = grainEntries.Length == 0
            ? $"Exported {snapshot.Notes.Length} rule(s), {snapshot.Facts.Length} fact(s), and {snapshot.Episodes.Length} episode(s)."
            : $"Exported {snapshot.Notes.Length} rule(s), {snapshot.Facts.Length} fact(s), {snapshot.Episodes.Length} episode(s), and {grainEntries.Length} memory grain(s).";
        return (
            state with { Apps = state.Apps with { MemoryExportJson = json, MemoryNotice = notice, Error = null } },
            new SettingsActionResult(notice));
    }

    public static async Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemoryBulkClearAsync(
        SettingsTurn turn, SettingsAppState state, SettingsMemoryBulkClear req)
    {
        var confirmation = string.IsNullOrWhiteSpace(req.Confirmation) ? state.Apps.MemoryClearConfirmation : req.Confirmation;
        if (Decision.Check("memory-bulk-clear", SettingsRules.MemoryForgetConfirmationRule(confirmation)) is { } refused)
        {
            return (state with { Apps = state.Apps with { Error = string.Join(" ", refused.Rejection.Messages) } }, SettingsActionResult.Refused(refused.Rejection));
        }
        if (turn.OptionalNeuron<IMemory>(IMemory.DefaultKey) is not { } memory) { return MemoryUnavailable(state); }

        var snapshot = await memory.Read();
        var removed = 0;
        foreach (var id in snapshot.Notes.Select(static n => n.Id).Concat(snapshot.Facts.Select(static f => f.Id)).Concat(snapshot.Episodes.Select(static e => e.Id)).Distinct(StringComparer.Ordinal))
        {
            if (await memory.Delete(id)) { removed++; }
        }
        if (turn.OptionalNeuron<IPersonalMemory>(IPersonalMemory.DefaultKey) is { } personalMemory)
        {
            try
            {
                var catalog = await personalMemory.ListEntries(take: 1_000);
                foreach (var entry in catalog)
                {
                    if (await personalMemory.ForgetEntry(entry.MemoryId)) { removed++; }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                turn.Log.LogWarning(ex, "Clearing per-memory grain catalog skipped.");
            }
        }

        var nextApps = await LoadMemoryAsync(turn, state.Apps with
        {
            MemoryClearConfirmation = "",
            MemoryEditingId = null,
            MemoryUndo = null,
            MemoryExportJson = null,
            Error = null,
            MemoryNotice = $"Cleared {removed} memory item(s).",
        });
        return (state with { Apps = nextApps }, new SettingsActionResult(nextApps.MemoryNotice!));
    }

    public static Task<(SettingsAppState Next, SettingsActionResult Outcome)?> HandleMemorySubmittedAsync(
        SettingsTurn turn, SettingsAppState state, string form, Func<string, string> val, Func<string, int, int> intVal)
    {
        switch (form)
        {
            case SettingsControls.MemoryAddRuleForm:
                var ruleScope = val("scope");
                return Wrap(MemorySaveRuleAsync(turn, state, new SettingsMemorySaveRule(
                    val("subject"), val("ruleText"), string.IsNullOrWhiteSpace(ruleScope) ? "owner" : ruleScope, intVal("importance", 9))));

            case SettingsControls.MemoryAddFactForm:
                return Wrap(MemorySaveFactAsync(turn, state, new SettingsMemorySaveFact(val("subject"), val("text"), intVal("importance", 5))));

            case SettingsControls.MemoryEditItemForm:
                var editing = (state.Apps.MemoryItems ?? []).FirstOrDefault(i => string.Equals(i.Id, state.Apps.MemoryEditingId, StringComparison.Ordinal));
                if (editing is null) { return Task.FromResult<(SettingsAppState, SettingsActionResult)?>(null); }
                if (string.Equals(editing.Kind, "fact", StringComparison.OrdinalIgnoreCase))
                {
                    return Wrap(MemorySaveFactAsync(turn, state, new SettingsMemorySaveFact(val("subject"), val("text"), intVal("importance", editing.Importance), ReplaceId: editing.Id)));
                }
                var updatedScope = val("scope");
                return Wrap(MemorySaveRuleAsync(turn, state, new SettingsMemorySaveRule(
                    val("subject"), val("text"), string.IsNullOrWhiteSpace(updatedScope) ? editing.Scope : updatedScope, intVal("importance", editing.Importance), ReplaceId: editing.Id)));

            default:
                return Task.FromResult<(SettingsAppState, SettingsActionResult)?>(null);
        }

        static async Task<(SettingsAppState, SettingsActionResult)?> Wrap(Task<(SettingsAppState, SettingsActionResult)> task) => await task;
    }

    private static (SettingsAppState Next, SettingsActionResult Outcome) MemoryUnavailable(SettingsAppState state)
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
            var allItems = new List<MemoryEntryView>(rules.Length + facts.Length + snapshot.Episodes.Length);
            var scopes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var note in rules)
            {
                if (!string.IsNullOrWhiteSpace(note.Scope)) { scopes.Add(note.Scope); }
                allItems.Add(new MemoryEntryView(note.Id, note.Kind, note.Scope, note.Trust.ToString(), note.Subject, note.Body, note.Importance, note.RecordedAt));
            }
            foreach (var fact in facts)
            {
                allItems.Add(new MemoryEntryView(fact.Id, "fact", "facts", MemoryTrust.Owner.ToString(), fact.Subject, fact.Text, fact.Importance, fact.RecordedAt));
            }
            foreach (var episode in snapshot.Episodes)
            {
                allItems.Add(new MemoryEntryView(episode.Id, "episode", "episodes", MemoryTrust.Agent.ToString(), episode.Agent, episode.Summary, episode.Importance, episode.RecordedAt, episode.Agent));
            }

            if (turn.OptionalNeuron<IPersonalMemory>(IPersonalMemory.DefaultKey) is { } personalMemory)
            {
                try
                {
                    var seenIds = allItems.Select(static i => i.Id).ToHashSet(StringComparer.Ordinal);
                    var queryText = basis.MemoryQuery.Trim();
                    if (queryText.Length == 0)
                    {
                        var catalogHeaders = await personalMemory.ListEntries(take: 64);
                        foreach (var header in catalogHeaders)
                        {
                            if (!seenIds.Add(header.MemoryId)) { continue; }
                            var kindLabel = header.Kind.ToString().ToLowerInvariant();
                            scopes.Add($"personal:{kindLabel}");
                            allItems.Add(new MemoryEntryView(
                                header.MemoryId,
                                "episode",
                                $"personal:{kindLabel}",
                                header.Trust == MemoryTrustLevel.OwnerDirect || header.Trust == MemoryTrustLevel.OwnerRule
                                    ? MemoryTrust.Owner.ToString()
                                    : MemoryTrust.Agent.ToString(),
                                header.Title,
                                header.Summary,
                                header.Importance,
                                header.OccurredAt,
                                kindLabel));
                        }
                    }

                    var personalHits = await personalMemory.Search(new PersonalMemorySearchRequest(
                        Query: queryText,
                        Limit: 24));
                    foreach (var hit in personalHits)
                    {
                        var effectiveId = !string.IsNullOrWhiteSpace(hit.MemoryId) ? hit.MemoryId! : hit.Id;
                        if (!seenIds.Add(effectiveId)) { continue; }
                        scopes.Add($"personal:{hit.Kind}");
                        allItems.Add(new MemoryEntryView(
                            effectiveId,
                            "episode",
                            $"personal:{hit.Kind}",
                            MemoryTrust.Agent.ToString(),
                            hit.Title,
                            hit.Snippet,
                            7,
                            hit.OccurredAt ?? DateTimeOffset.UnixEpoch,
                            hit.Kind));
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    turn.Log.LogWarning(ex, "Loading personal Qdrant/RelateDB memories in Settings skipped.");
                }
            }

            var query = basis.MemoryQuery.Trim();
            if (query.Length > 0)
            {
                var recalled = await memory.Recall(query, limit: 24);
                var hitOrder = new Dictionary<string, int>(StringComparer.Ordinal);
                for (var i = 0; i < recalled.Length; i++) { hitOrder.TryAdd(recalled[i].Id, i); }

                allItems =
                [
                    .. allItems
                        .Where(item => hitOrder.ContainsKey(item.Id)
                            || item.Subject.Contains(query, StringComparison.OrdinalIgnoreCase)
                            || item.Text.Contains(query, StringComparison.OrdinalIgnoreCase)
                            || item.Scope.Contains(query, StringComparison.OrdinalIgnoreCase))
                        .OrderBy(item => hitOrder.TryGetValue(item.Id, out var rank) ? rank : int.MaxValue)
                        .ThenByDescending(static item => item.Importance)
                        .ThenByDescending(static item => item.RecordedAt),
                ];
            }
            else
            {
                allItems = [.. allItems.OrderByDescending(static item => item.Importance).ThenByDescending(static item => item.RecordedAt)];
            }

            return basis with
            {
                MemoryAvailable = true,
                MemoryItems = [.. allItems],
                MemoryScopes = [.. scopes.OrderBy(static s => s, StringComparer.OrdinalIgnoreCase)],
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            turn.Log.LogWarning(ex, "Loading memory snapshot failed.");
            return basis with { MemoryAvailable = false, Error = ex.Message };
        }
    }
}
