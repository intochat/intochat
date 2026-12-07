/*
# SettingsApp.Apps
Bounded Installed Applications, per-app IAppSettings pages, and Ino Memory CRUD/Search slice of System Settings.
*/
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Settings;

public sealed record MemoryEntryView(
    string Id,
    string Kind,
    string Scope,
    string Trust,
    string Subject,
    string Text,
    int Importance,
    DateTimeOffset RecordedAt,
    string? Agent = null);

public sealed record MemoryUndoEntry(
    string Id,
    string Kind,
    string Scope,
    string Subject,
    string Text,
    int Importance,
    string? Agent = null);

public sealed record AppsSettingsState(
    string Section = "apps",
    string? SubPage = null,
    AppTile[]? Apps = null,
    string[]? DeployedUnits = null,
    AppSettingsPage? Page = null,
    string ToolQuery = "",
    string? Error = null,
    string? OpenSchema = null,
    string MemoryQuery = "",
    string MemoryScope = "all",
    MemoryEntryView[]? MemoryItems = null,
    string[]? MemoryScopes = null,
    string? MemoryEditingId = null,
    MemoryUndoEntry? MemoryUndo = null,
    string? MemoryExportJson = null,
    string MemoryClearConfirmation = "",
    string? MemoryNotice = null,
    bool MemoryAvailable = true)
{
    public AppsSettingsState() : this(Section: "apps") { }
}

public sealed partial class SettingsApp
{
    public const string TogglePrefix = "app-toggle-";

    private IInstalledApps? InstalledApps => OptionalNeuron<IInstalledApps>(IInstalledApps.DefaultKey);
    private IMemory? Memory => OptionalNeuron<IMemory>(IMemory.DefaultKey);

    internal static bool IsBuiltInAppsPage(string subPage) => string.Equals(subPage, "memory", StringComparison.OrdinalIgnoreCase);

    internal static string AppTitleOf(AppsSettingsState state, string app)
        => state.Apps?.FirstOrDefault(a => string.Equals(a.Id, app, StringComparison.OrdinalIgnoreCase))?.Title ?? app;

    internal static string ToggleKey(string rowId) => TogglePrefix + Uri.EscapeDataString(rowId);

    private async Task<SettingsAppState> HydrateAppsSliceAsync(SettingsAppState basis, string? subPage)
    {
        var apps = await TryListAppsAsync();
        var nextApps = basis.Apps with { Section = "apps", SubPage = subPage, Apps = apps, Error = null };
        if (string.IsNullOrWhiteSpace(subPage))
        {
            nextApps = nextApps with { Page = null, ToolQuery = "", DeployedUnits = await TryReadDeployedUnitsAsync() };
        }
        else if (IsBuiltInAppsPage(subPage))
        {
            nextApps = await LoadMemoryAsync(nextApps with { Page = null, ToolQuery = "", MemoryEditingId = null });
        }
        else
        {
            var page = await TryReadAppPageAsync(subPage);
            if (!string.Equals(subPage, State.Apps.SubPage, StringComparison.Ordinal)) { nextApps = nextApps with { ToolQuery = "" }; }
            nextApps = nextApps with { Page = page };
            await FollowAppTogglesAsync(page);
        }

        return basis with { Apps = nextApps };
    }

    [On]
    public Task ApplyAppSetting(SettingsAppSettingApply apply)
    {
        ArgumentNullException.ThrowIfNull(apply);
        return ApplyAppSettingCoreAsync(apply.App, new AppSettingChange(apply.RowId, apply.On));
    }

    private Task HandleAppSettingToggledAsync(string key, bool isOn)
    {
        var subPage = State.SubPage ?? State.Apps.SubPage;
        if (string.IsNullOrWhiteSpace(subPage)) { return Task.CompletedTask; }
        var row = Uri.UnescapeDataString(key[TogglePrefix.Length..]);
        var current = State.Apps.Page?.Sections.SelectMany(static s => s.Rows).FirstOrDefault(r => string.Equals(r.Id, row, StringComparison.Ordinal));
        return current is { Kind: AppSettingRowKind.Toggle } && current.On != isOn
            ? ApplyAppSettingCoreAsync(subPage, new AppSettingChange(row, isOn))
            : Task.CompletedTask;
    }

    [On]
    public Task AppFilter(SettingsAppFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return Show(State with { Apps = State.Apps with { ToolQuery = filter.Value?.Trim() ?? "" } });
    }

    [On]
    public Task AppToggleSchema(SettingsAppToggleSchema toggle)
    {
        ArgumentNullException.ThrowIfNull(toggle);
        var openSchema = string.Equals(State.Apps.OpenSchema, toggle.RowId, StringComparison.Ordinal) ? null : toggle.RowId;
        return Show(State with { Apps = State.Apps with { OpenSchema = openSchema } });
    }

    [On]
    public async Task MemorySearch(SettingsMemorySearch search)
    {
        ArgumentNullException.ThrowIfNull(search);
        var nextApps = await LoadMemoryAsync(State.Apps with { MemoryQuery = search.Value?.Trim() ?? "", MemoryNotice = null, Error = null });
        await Show(State with { Apps = nextApps });
    }

    [On]
    public Task MemorySetScope(SettingsMemorySetScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var normalized = string.IsNullOrWhiteSpace(scope.Scope) ? "all" : scope.Scope.Trim();
        return Show(State with { Apps = State.Apps with { MemoryScope = normalized, MemoryEditingId = null, MemoryNotice = null, Error = null } });
    }

    [On]
    public Task MemoryBeginEdit(SettingsMemoryBeginEdit edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        var id = string.IsNullOrWhiteSpace(edit.ItemId) ? null : edit.ItemId.Trim();
        var nextId = string.Equals(State.Apps.MemoryEditingId, id, StringComparison.Ordinal) ? null : id;
        return Show(State with { Apps = State.Apps with { MemoryEditingId = nextId, Error = null } });
    }

    [On] public Task MemoryCancelEdit(SettingsMemoryCancelEdit _) => Show(State with { Apps = State.Apps with { MemoryEditingId = null, Error = null } });
    [On] public Task MemoryClearExport(SettingsMemoryClearExport _) => Show(State with { Apps = State.Apps with { MemoryExportJson = null } });

    [On]
    public Task MemoryClearInput(SettingsMemoryClearInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return Show(State with { Apps = State.Apps with { MemoryClearConfirmation = input.Value ?? "" } });
    }

    [On]
    public async Task MemorySaveRule(SettingsMemorySaveRule req)
    {
        ArgumentNullException.ThrowIfNull(req);
        if (Decision.Check("memory-save-rule", SettingsRules.MemorySubjectRequiredRule(req.Subject), SettingsRules.MemoryTextRequiredRule(req.RuleText)) is { } refused)
        {
            await RejectAsync(State with { Apps = State.Apps with { Error = string.Join(" ", refused.Rejection.Messages) } }, refused.Rejection);
            return;
        }
        if (Memory is not { } memory) { await ReportMemoryUnavailableAsync(); return; }

        var subject = req.Subject.Trim();
        var ruleText = req.RuleText.Trim();
        var scope = string.IsNullOrWhiteSpace(req.Scope) ? "owner" : req.Scope.Trim();
        if (!string.IsNullOrWhiteSpace(req.ReplaceId))
        {
            var existing = (State.Apps.MemoryItems ?? []).FirstOrDefault(i => string.Equals(i.Id, req.ReplaceId, StringComparison.Ordinal));
            if (existing is not null
                && (!string.Equals(existing.Subject, subject, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(existing.Scope, scope, StringComparison.OrdinalIgnoreCase)))
            {
                await memory.Delete(existing.Id);
            }
        }

        await memory.RememberRule(subject, ruleText, scope, Math.Clamp(req.Importance, 1, 10));
        var nextApps = await LoadMemoryAsync(State.Apps with { MemoryEditingId = null, Error = null, MemoryNotice = $"Saved rule '{subject}' under scope '{scope}'." });
        await ApplyOutcomeAsync(State with { Apps = nextApps }, new SettingsActionResult(nextApps.MemoryNotice!));
    }

    [On]
    public async Task MemorySaveFact(SettingsMemorySaveFact req)
    {
        ArgumentNullException.ThrowIfNull(req);
        if (Decision.Check("memory-save-fact", SettingsRules.MemorySubjectRequiredRule(req.Subject), SettingsRules.MemoryTextRequiredRule(req.Text)) is { } refused)
        {
            await RejectAsync(State with { Apps = State.Apps with { Error = string.Join(" ", refused.Rejection.Messages) } }, refused.Rejection);
            return;
        }
        if (Memory is not { } memory) { await ReportMemoryUnavailableAsync(); return; }

        var subject = req.Subject.Trim();
        if (!string.IsNullOrWhiteSpace(req.ReplaceId)) { await memory.Delete(req.ReplaceId.Trim()); }
        await memory.RememberFact(subject, req.Text.Trim(), Math.Clamp(req.Importance, 1, 10));
        var nextApps = await LoadMemoryAsync(State.Apps with { MemoryEditingId = null, Error = null, MemoryNotice = $"Saved fact '{subject}'." });
        await ApplyOutcomeAsync(State with { Apps = nextApps }, new SettingsActionResult(nextApps.MemoryNotice!));
    }

    [On]
    public async Task MemoryDelete(SettingsMemoryDelete req)
    {
        ArgumentNullException.ThrowIfNull(req);
        var itemId = req.ItemId?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(itemId)) { await ApplyOutcomeAsync(State, new SettingsActionResult("Specify a memory item id to delete.")); return; }
        if (Memory is not { } memory) { await ReportMemoryUnavailableAsync(); return; }

        var existing = (State.Apps.MemoryItems ?? []).FirstOrDefault(i => string.Equals(i.Id, itemId, StringComparison.Ordinal));
        if (!await memory.Delete(itemId))
        {
            var notFound = $"Memory item '{itemId}' was not found.";
            await ApplyOutcomeAsync(State with { Apps = State.Apps with { MemoryNotice = notFound, Error = null } }, new SettingsActionResult(notFound));
            return;
        }

        var undo = existing is null ? null : new MemoryUndoEntry(existing.Id, existing.Kind, existing.Scope, existing.Subject, existing.Text, existing.Importance, existing.Agent);
        var nextApps = await LoadMemoryAsync(State.Apps with
        {
            MemoryEditingId = string.Equals(State.Apps.MemoryEditingId, itemId, StringComparison.Ordinal) ? null : State.Apps.MemoryEditingId,
            MemoryUndo = undo,
            Error = null,
            MemoryNotice = existing is null ? "Deleted memory item." : $"Deleted '{existing.Subject}'.",
        });
        await ApplyOutcomeAsync(State with { Apps = nextApps }, new SettingsActionResult(nextApps.MemoryNotice!));
    }

    [On]
    public async Task MemoryUndoDelete(SettingsMemoryUndoDelete _)
    {
        if (State.Apps.MemoryUndo is not { } undo) { await ApplyOutcomeAsync(State, new SettingsActionResult("Nothing to undo.")); return; }
        if (Memory is not { } memory) { await ReportMemoryUnavailableAsync(); return; }

        if (string.Equals(undo.Kind, "fact", StringComparison.OrdinalIgnoreCase)) { await memory.RememberFact(undo.Subject, undo.Text, undo.Importance); }
        else if (string.Equals(undo.Kind, "episode", StringComparison.OrdinalIgnoreCase)) { await memory.CaptureEpisode(string.IsNullOrWhiteSpace(undo.Agent) ? "owner" : undo.Agent, undo.Text, undo.Importance); }
        else { await memory.RememberRule(undo.Subject, undo.Text, string.IsNullOrWhiteSpace(undo.Scope) ? "owner" : undo.Scope, undo.Importance); }

        var nextApps = await LoadMemoryAsync(State.Apps with { MemoryUndo = null, Error = null, MemoryNotice = $"Restored '{undo.Subject}'." });
        await ApplyOutcomeAsync(State with { Apps = nextApps }, new SettingsActionResult(nextApps.MemoryNotice!));
    }

    [On]
    public async Task MemoryExport(SettingsMemoryExport _)
    {
        if (Memory is not { } memory) { await ReportMemoryUnavailableAsync(); return; }
        var snapshot = await memory.Export();
        var json = JsonSerializer.Serialize(snapshot, SettingsMemoryJson.Default.MemorySnapshot);
        var notice = $"Exported {snapshot.Notes.Length} rule(s), {snapshot.Facts.Length} fact(s), and {snapshot.Episodes.Length} episode(s).";
        await ApplyOutcomeAsync(
            State with { Apps = State.Apps with { MemoryExportJson = json, MemoryNotice = notice, Error = null } },
            new SettingsActionResult(notice));
    }

    [On]
    public async Task MemoryBulkClear(SettingsMemoryBulkClear req)
    {
        ArgumentNullException.ThrowIfNull(req);
        var confirmation = string.IsNullOrWhiteSpace(req.Confirmation) ? State.Apps.MemoryClearConfirmation : req.Confirmation;
        if (Decision.Check("memory-bulk-clear", SettingsRules.MemoryForgetConfirmationRule(confirmation)) is { } refused)
        {
            await RejectAsync(State with { Apps = State.Apps with { Error = string.Join(" ", refused.Rejection.Messages) } }, refused.Rejection);
            return;
        }
        if (Memory is not { } memory) { await ReportMemoryUnavailableAsync(); return; }

        var snapshot = await memory.Read();
        var removed = 0;
        foreach (var id in snapshot.Notes.Select(static n => n.Id).Concat(snapshot.Facts.Select(static f => f.Id)).Concat(snapshot.Episodes.Select(static e => e.Id)).Distinct(StringComparer.Ordinal))
        {
            if (await memory.Delete(id)) { removed++; }
        }

        var nextApps = await LoadMemoryAsync(State.Apps with
        {
            MemoryClearConfirmation = "",
            MemoryEditingId = null,
            MemoryUndo = null,
            MemoryExportJson = null,
            Error = null,
            MemoryNotice = $"Cleared {removed} memory item(s).",
        });
        await ApplyOutcomeAsync(State with { Apps = nextApps }, new SettingsActionResult(nextApps.MemoryNotice!));
    }

    private Task ReportMemoryUnavailableAsync()
    {
        const string msg = "Memory service is unavailable in this host.";
        return ApplyOutcomeAsync(State with { Apps = State.Apps with { Error = msg, MemoryAvailable = false } }, new SettingsActionResult(msg));
    }

    private Task HandleMemorySubmittedAsync(string form, Func<string, string> val, Func<string, int, int> intVal)
    {
        switch (form)
        {
            case SettingsControls.MemoryAddRuleForm:
                var ruleScope = val("scope");
                return MemorySaveRule(new SettingsMemorySaveRule(
                    val("subject"), val("ruleText"), string.IsNullOrWhiteSpace(ruleScope) ? "owner" : ruleScope, intVal("importance", 9)));

            case SettingsControls.MemoryAddFactForm:
                return MemorySaveFact(new SettingsMemorySaveFact(val("subject"), val("text"), intVal("importance", 5)));

            case SettingsControls.MemoryEditItemForm:
                var editing = (State.Apps.MemoryItems ?? []).FirstOrDefault(i => string.Equals(i.Id, State.Apps.MemoryEditingId, StringComparison.Ordinal));
                if (editing is null) { return Task.CompletedTask; }
                if (string.Equals(editing.Kind, "fact", StringComparison.OrdinalIgnoreCase))
                {
                    return MemorySaveFact(new SettingsMemorySaveFact(val("subject"), val("text"), intVal("importance", editing.Importance), ReplaceId: editing.Id));
                }
                var updatedScope = val("scope");
                return MemorySaveRule(new SettingsMemorySaveRule(
                    val("subject"), val("text"), string.IsNullOrWhiteSpace(updatedScope) ? editing.Scope : updatedScope, intVal("importance", editing.Importance), ReplaceId: editing.Id));

            default:
                return Task.CompletedTask;
        }
    }

    private async Task<AppsSettingsState> LoadMemoryAsync(AppsSettingsState basis)
    {
        if (Memory is not { } memory) { return basis with { MemoryAvailable = false, MemoryItems = [], MemoryScopes = [] }; }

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
            Log.LogWarning(ex, "Loading memory snapshot failed.");
            return basis with { MemoryAvailable = false, Error = ex.Message };
        }
    }

    private async Task ApplyAppSettingCoreAsync(string app, AppSettingChange change)
    {
        if (string.IsNullOrWhiteSpace(app) || TryBrainOrNull() is not { } brain) { return; }
        try
        {
            var page = await Brain.Get<IAppSettings>(IAppSettings.NeuronIdOf(brain, app)).Apply(change);
            await FollowAppTogglesAsync(page);
            var nextApps = State.Apps with { Page = page, Error = null };
            await UpdateAsync(State with { Apps = nextApps, Status = page.Notice ?? $"Saved {AppTitleOf(nextApps, app)} settings." });
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogWarning(error, "Applying {Row} on {App}'s settings failed.", change.RowId, app);
            await UpdateAsync(State with { Apps = State.Apps with { Error = error.Message }, Status = error.Message });
        }
    }

    private async Task FollowAppTogglesAsync(AppSettingsPage? page)
    {
        foreach (var row in page?.Sections.SelectMany(static s => s.Rows) ?? [])
        {
            if (row.Kind == AppSettingRowKind.Toggle) { await FollowChild<IToggleSwitchControl, DigitalBrain.UI.Commands.Toggled>(ToggleKey(row.Id)); }
        }
    }

    private async Task<AppSettingsPage?> TryReadAppPageAsync(string app)
    {
        if (TryBrainOrNull() is not { } brain) { return null; }
        try { return await Brain.Get<IAppSettings>(IAppSettings.NeuronIdOf(brain, app)).Read(); }
        catch (Exception error) when (error is not OperationCanceledException) { Log.LogDebug(error, "{App} has no settings of its own.", app); return null; }
    }

    private async Task<AppTile[]> TryListAppsAsync()
    {
        try
        {
            if (InstalledApps is not { } installed) { return State.Apps.Apps ?? []; }
            var tiles = await installed.List();
            return [.. tiles.Where(static t => !ShippedApps.Services.Contains(t.Id)).OrderBy(static t => t.Title, StringComparer.OrdinalIgnoreCase)];
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "Installed apps optional."); return State.Apps.Apps ?? []; }
    }

    private async Task<string[]> TryReadDeployedUnitsAsync()
    {
        try
        {
            if (BehaviorHost is not { } host) { return State.Apps.DeployedUnits ?? []; }
            var mounted = await host.ListMounted();
            return [.. mounted.Select(m => m.ScriptId).Where(id => !string.IsNullOrWhiteSpace(id)).OrderBy(id => id, StringComparer.Ordinal)];
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "BehaviorHost optional."); return State.Apps.DeployedUnits ?? []; }
    }
}
