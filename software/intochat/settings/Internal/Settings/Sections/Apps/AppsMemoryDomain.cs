using IntoChat.Software.Settings.Internal.Settings.Contracts;
using IntoChat.Software.Settings.Internal.Settings.Fields;
using IntoChat.Sdk.Memory;

namespace IntoChat.Software.Settings.Internal.Settings.Sections.Apps;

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
        if (turn.OptionalNeuron<IBrainMemory>(IBrainMemory.DefaultKey) is not { } memory) { return AppsMemoryLoader.MemoryUnavailable(state); }

        var (subject, ruleText, scope) = (req.Subject.Trim(), req.RuleText.Trim(), string.IsNullOrWhiteSpace(req.Scope) ? "owner" : req.Scope.Trim());
        if (!string.IsNullOrWhiteSpace(req.ReplaceId)) { _ = await memory.ForgetMemory(req.ReplaceId.Trim()); }
        _ = await memory.RememberFactOrRule(subject, ruleText, kind: "rule", scope: scope, importance: Math.Clamp(req.Importance, 1, 10));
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
        if (turn.OptionalNeuron<IBrainMemory>(IBrainMemory.DefaultKey) is not { } memory) { return AppsMemoryLoader.MemoryUnavailable(state); }

        var subject = req.Subject.Trim();
        if (!string.IsNullOrWhiteSpace(req.ReplaceId)) { _ = await memory.ForgetMemory(req.ReplaceId.Trim()); }
        _ = await memory.RememberFactOrRule(subject, req.Text.Trim(), kind: "fact", scope: "owner", importance: Math.Clamp(req.Importance, 1, 10));
        var nextApps = await AppsMemoryLoader.LoadMemoryAsync(turn, state.Apps with { MemoryEditingId = null, Error = null, MemoryNotice = $"Saved fact '{subject}'." });
        return (state with { Apps = nextApps }, new SettingsActionResult(nextApps.MemoryNotice!));
    }

    public static async Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemoryDeleteAsync(
        SettingsTurn turn, SettingsAppState state, SettingsMemoryDelete req)
    {
        var itemId = req.ItemId?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(itemId)) { return (state, new SettingsActionResult("Specify a memory item id to delete.")); }
        if (turn.OptionalNeuron<IBrainMemory>(IBrainMemory.DefaultKey) is not { } memory) { return AppsMemoryLoader.MemoryUnavailable(state); }

        var existing = (state.Apps.MemoryItems ?? []).FirstOrDefault(i => string.Equals(i.Id, itemId, StringComparison.Ordinal));
        if (!await memory.ForgetMemory(itemId))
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
        if (turn.OptionalNeuron<IBrainMemory>(IBrainMemory.DefaultKey) is not { } memory) { return AppsMemoryLoader.MemoryUnavailable(state); }

        _ = await memory.RememberFactOrRule(undo.Subject, undo.Text, kind: undo.Kind, scope: string.IsNullOrWhiteSpace(undo.Scope) ? "owner" : undo.Scope, importance: undo.Importance);
        var nextApps = await AppsMemoryLoader.LoadMemoryAsync(turn, state.Apps with { MemoryUndo = null, Error = null, MemoryNotice = $"Restored '{undo.Subject}'." });
        return (state with { Apps = nextApps }, new SettingsActionResult(nextApps.MemoryNotice!));
    }

    public static async Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemoryExportAsync(SettingsTurn turn, SettingsAppState state)
    {
        if (turn.OptionalNeuron<IBrainMemory>(IBrainMemory.DefaultKey) is not { } memory) { return AppsMemoryLoader.MemoryUnavailable(state); }
        var hits = await memory.SearchMemory(string.Empty, limit: 24);
        var json = JsonSerializer.Serialize(hits, SettingsMemoryJson.Default.BrainMemoryHitArray);
        var notice = $"Exported {hits.Length} memory item(s).";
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
        if (turn.OptionalNeuron<IBrainMemory>(IBrainMemory.DefaultKey) is not { } memory) { return AppsMemoryLoader.MemoryUnavailable(state); }

        var hits = await memory.SearchMemory(string.Empty, limit: 24);
        var removed = 0;
        foreach (var hit in hits)
        {
            if (await memory.ForgetMemory(hit.Id)) { removed++; }
        }

        var nextApps = await AppsMemoryLoader.LoadMemoryAsync(turn, state.Apps with { MemoryClearConfirmation = "", MemoryEditingId = null, MemoryUndo = null, MemoryExportJson = null, Error = null, MemoryNotice = $"Cleared {removed} memory item(s)." });
        return (state with { Apps = nextApps }, new SettingsActionResult(nextApps.MemoryNotice!));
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
