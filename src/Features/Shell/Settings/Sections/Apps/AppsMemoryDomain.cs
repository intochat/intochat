using System.Text.Json;
using DigitalBrain.Rules;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Modules.AI.Memory;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Settings.Sections;

internal static class AppsMemoryDomain
{
    public static async Task<SettingsAppState> MemorySearchAsync(SettingsTurn turn, SettingsAppState state, string? query)
    {
        var nextApps = await AppsMemoryLoader.LoadMemoryAsync(turn, state.Apps with { MemoryQuery = query?.Trim() ?? "", MemoryNotice = null, Error = null });
        return state with { Apps = nextApps };
    }

    public static async Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemorySaveRuleAsync(
        SettingsTurn turn, SettingsAppState state, SettingsMemorySaveRule req)
    {
        if (Decision.Check("memory-save-rule", SettingsRules.MemorySubjectRequiredRule(req.Subject), SettingsRules.MemoryTextRequiredRule(req.RuleText)) is { } refused)
        {
            return (state with { Apps = state.Apps with { Error = string.Join(" ", refused.Rejection.Messages) } }, SettingsActionResult.Refused(refused.Rejection));
        }
        if (turn.OptionalNeuron<IMemory>(IMemory.DefaultKey) is not { } memory) { return AppsMemoryLoader.MemoryUnavailable(state); }

        var (subject, ruleText, scope) = (req.Subject.Trim(), req.RuleText.Trim(), string.IsNullOrWhiteSpace(req.Scope) ? "owner" : req.Scope.Trim());
        if (!string.IsNullOrWhiteSpace(req.ReplaceId)
            && (state.Apps.MemoryItems ?? []).FirstOrDefault(i => string.Equals(i.Id, req.ReplaceId, StringComparison.Ordinal)) is { } existing
            && (!string.Equals(existing.Subject, subject, StringComparison.OrdinalIgnoreCase) || !string.Equals(existing.Scope, scope, StringComparison.OrdinalIgnoreCase)))
        {
            await memory.Delete(existing.Id);
        }

        await memory.RememberRule(subject, ruleText, scope, Math.Clamp(req.Importance, 1, 10));
        var nextApps = await AppsMemoryLoader.LoadMemoryAsync(turn, state.Apps with { MemoryEditingId = null, Error = null, MemoryNotice = $"Saved rule '{subject}' under scope '{scope}'." });
        return (state with { Apps = nextApps }, new SettingsActionResult(nextApps.MemoryNotice!));
    }

    public static async Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemorySaveFactAsync(
        SettingsTurn turn, SettingsAppState state, SettingsMemorySaveFact req)
    {
        if (Decision.Check("memory-save-fact", SettingsRules.MemorySubjectRequiredRule(req.Subject), SettingsRules.MemoryTextRequiredRule(req.Text)) is { } refused)
        {
            return (state with { Apps = state.Apps with { Error = string.Join(" ", refused.Rejection.Messages) } }, SettingsActionResult.Refused(refused.Rejection));
        }
        if (turn.OptionalNeuron<IMemory>(IMemory.DefaultKey) is not { } memory) { return AppsMemoryLoader.MemoryUnavailable(state); }

        var subject = req.Subject.Trim();
        if (!string.IsNullOrWhiteSpace(req.ReplaceId)) { await memory.Delete(req.ReplaceId.Trim()); }
        await memory.RememberFact(subject, req.Text.Trim(), Math.Clamp(req.Importance, 1, 10));
        var nextApps = await AppsMemoryLoader.LoadMemoryAsync(turn, state.Apps with { MemoryEditingId = null, Error = null, MemoryNotice = $"Saved fact '{subject}'." });
        return (state with { Apps = nextApps }, new SettingsActionResult(nextApps.MemoryNotice!));
    }

    public static async Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemoryDeleteAsync(
        SettingsTurn turn, SettingsAppState state, SettingsMemoryDelete req)
    {
        var itemId = req.ItemId?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(itemId)) { return (state, new SettingsActionResult("Specify a memory item id to delete.")); }
        if (turn.OptionalNeuron<IMemory>(IMemory.DefaultKey) is not { } memory) { return AppsMemoryLoader.MemoryUnavailable(state); }

        var existing = (state.Apps.MemoryItems ?? []).FirstOrDefault(i => string.Equals(i.Id, itemId, StringComparison.Ordinal));
        var deleted = await memory.Delete(itemId);
        if (turn.OptionalNeuron<IPersonalMemory>(IPersonalMemory.DefaultKey) is { } pm && await pm.ForgetEntry(itemId)) { deleted = true; }
        if (!deleted)
        {
            var notFound = $"Memory item '{itemId}' was not found.";
            return (state with { Apps = state.Apps with { MemoryNotice = notFound, Error = null } }, new SettingsActionResult(notFound));
        }

        var undo = existing is null ? null : new MemoryUndoEntry(existing.Id, existing.Kind, existing.Scope, existing.Subject, existing.Text, existing.Importance, existing.Agent);
        var nextApps = await AppsMemoryLoader.LoadMemoryAsync(turn, state.Apps with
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
        if (turn.OptionalNeuron<IMemory>(IMemory.DefaultKey) is not { } memory) { return AppsMemoryLoader.MemoryUnavailable(state); }

        if (string.Equals(undo.Kind, "fact", StringComparison.OrdinalIgnoreCase)) { await memory.RememberFact(undo.Subject, undo.Text, undo.Importance); }
        else if (string.Equals(undo.Kind, "episode", StringComparison.OrdinalIgnoreCase)) { await memory.CaptureEpisode(string.IsNullOrWhiteSpace(undo.Agent) ? "owner" : undo.Agent, undo.Text, undo.Importance); }
        else { await memory.RememberRule(undo.Subject, undo.Text, string.IsNullOrWhiteSpace(undo.Scope) ? "owner" : undo.Scope, undo.Importance); }

        var nextApps = await AppsMemoryLoader.LoadMemoryAsync(turn, state.Apps with { MemoryUndo = null, Error = null, MemoryNotice = $"Restored '{undo.Subject}'." });
        return (state with { Apps = nextApps }, new SettingsActionResult(nextApps.MemoryNotice!));
    }

    public static async Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemoryExportAsync(SettingsTurn turn, SettingsAppState state)
    {
        if (turn.OptionalNeuron<IMemory>(IMemory.DefaultKey) is not { } memory) { return AppsMemoryLoader.MemoryUnavailable(state); }
        var snapshot = await memory.Export();
        MemoryCatalogHeader[] grainEntries = await turn.ReadOptionalAsync<IPersonalMemory, MemoryCatalogHeader[]>(
            IPersonalMemory.DefaultKey, static pm => pm.ListEntries(take: 1_000), "IPersonalMemory.ListEntries") ?? [];
        var json = grainEntries.Length == 0
            ? JsonSerializer.Serialize(snapshot, SettingsMemoryJson.Default.MemorySnapshot)
            : JsonSerializer.Serialize(new FullMemoryExportBundle(snapshot.Revision, snapshot.Notes, snapshot.Facts, snapshot.Episodes, snapshot.Edges, grainEntries), SettingsMemoryJson.Default.FullMemoryExportBundle);
        var suffix = grainEntries.Length == 0 ? "." : $", and {grainEntries.Length} memory grain(s).";
        var notice = $"Exported {snapshot.Notes.Length} rule(s), {snapshot.Facts.Length} fact(s), and {snapshot.Episodes.Length} episode(s){suffix}";
        return (state with { Apps = state.Apps with { MemoryExportJson = json, MemoryNotice = notice, Error = null } }, new SettingsActionResult(notice));
    }

    public static async Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemoryBulkClearAsync(
        SettingsTurn turn, SettingsAppState state, SettingsMemoryBulkClear req)
    {
        var confirmation = string.IsNullOrWhiteSpace(req.Confirmation) ? state.Apps.MemoryClearConfirmation : req.Confirmation;
        if (Decision.Check("memory-bulk-clear", SettingsRules.MemoryForgetConfirmationRule(confirmation)) is { } refused)
        {
            return (state with { Apps = state.Apps with { Error = string.Join(" ", refused.Rejection.Messages) } }, SettingsActionResult.Refused(refused.Rejection));
        }
        if (turn.OptionalNeuron<IMemory>(IMemory.DefaultKey) is not { } memory) { return AppsMemoryLoader.MemoryUnavailable(state); }

        var snapshot = await memory.Read();
        var removed = 0;
        foreach (var id in snapshot.Notes.Select(static n => n.Id).Concat(snapshot.Facts.Select(static f => f.Id)).Concat(snapshot.Episodes.Select(static e => e.Id)).Distinct(StringComparer.Ordinal))
        {
            if (await memory.Delete(id)) { removed++; }
        }
        removed += await ClearPersonalEntriesAsync(turn);
        var nextApps = await AppsMemoryLoader.LoadMemoryAsync(turn, state.Apps with { MemoryClearConfirmation = "", MemoryEditingId = null, MemoryUndo = null, MemoryExportJson = null, Error = null, MemoryNotice = $"Cleared {removed} memory item(s)." });
        return (state with { Apps = nextApps }, new SettingsActionResult(nextApps.MemoryNotice!));
    }

    private static async Task<int> ClearPersonalEntriesAsync(SettingsTurn turn)
    {
        if (turn.OptionalNeuron<IPersonalMemory>(IPersonalMemory.DefaultKey) is not { } pm) { return 0; }
        var count = 0;
        try { foreach (var entry in await pm.ListEntries(take: 1_000)) { if (await pm.ForgetEntry(entry.MemoryId)) { count++; } } }
        catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogWarning(ex, "Clearing per-memory grain catalog skipped."); }
        return count;
    }

    public static Task<(SettingsAppState Next, SettingsActionResult Outcome)?> HandleMemorySubmittedAsync(
        SettingsTurn turn, SettingsAppState state, string form, Func<string, string> val, Func<string, int, int> intVal)
    {
        static async Task<(SettingsAppState, SettingsActionResult)?> Wrap(Task<(SettingsAppState, SettingsActionResult)> task) => await task;
        switch (form)
        {
            case SettingsControls.MemoryAddRuleForm:
                return Wrap(MemorySaveRuleAsync(turn, state, new SettingsMemorySaveRule(val("subject"), val("ruleText"), string.IsNullOrWhiteSpace(val("scope")) ? "owner" : val("scope"), intVal("importance", 9))));
            case SettingsControls.MemoryAddFactForm:
                return Wrap(MemorySaveFactAsync(turn, state, new SettingsMemorySaveFact(val("subject"), val("text"), intVal("importance", 5))));
            case SettingsControls.MemoryEditItemForm:
                if ((state.Apps.MemoryItems ?? []).FirstOrDefault(i => string.Equals(i.Id, state.Apps.MemoryEditingId, StringComparison.Ordinal)) is not { } editing)
                {
                    return Task.FromResult<(SettingsAppState, SettingsActionResult)?>(null);
                }

                return string.Equals(editing.Kind, "fact", StringComparison.OrdinalIgnoreCase)
                    ? Wrap(MemorySaveFactAsync(turn, state, new SettingsMemorySaveFact(val("subject"), val("text"), intVal("importance", editing.Importance), ReplaceId: editing.Id)))
                    : Wrap(MemorySaveRuleAsync(turn, state, new SettingsMemorySaveRule(val("subject"), val("text"), string.IsNullOrWhiteSpace(val("scope")) ? editing.Scope : val("scope"), intVal("importance", editing.Importance), ReplaceId: editing.Id)));
            default:
                return Task.FromResult<(SettingsAppState, SettingsActionResult)?>(null);
        }
    }
}
