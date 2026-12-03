/*
# AppsSettings
Sub-screen for installed applications and per-app settings under System Settings.
*/
using System.Globalization;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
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

// Settings > Apps: the installed apps, and one page per app. The page's frame (header, About) comes from the app catalog; an
// app with settings of its own hosts an IAppSettings neuron whose sections the page draws and hands each change back to.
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

[Neuron("settings.apps")]
[DigitalBrain.Access.OwnerSurface]
public sealed class AppsSettings : AggregateScreen<AppsSettingsState>
{
    public const string TogglePrefix = "app-toggle-";

    private IInstalledApps? InstalledApps => OptionalNeuron<IInstalledApps>(IInstalledApps.DefaultKey);
    private IBehaviorHost? BehaviorHost => OptionalNeuron<IBehaviorHost>(IBehaviorHost.DefaultKey);
    private IMemory? Memory => OptionalNeuron<IMemory>(IMemory.DefaultKey);

    private T? OptionalNeuron<T>(string key) where T : class
    {
        var type = DefaultNeuronTypeAttribute.Of(typeof(T));
        return type is not null && Context.ClassOf(type) is not null ? Brain.Get<T>(key) : null;
    }

    public AppsSettings() { }

    protected override string Title => IsBuiltInPage(State.SubPage ?? "") ? "Ino's memory" : "Apps";

    private ILogger Log => GetLogger();

    private SettingsChildren ChildBuilders => new(
        Child<IToggleSwitchControl, ToggleSwitchProps>,
        Child<IComboBoxControl, ComboBoxProps>,
        Child<IFormControl, FormProps>);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await FollowChild<IComboBoxControl, SelectionChanged>(SettingsControls.MemoryScope);
        await FollowChild<IFormControl, Submitted>(SettingsControls.MemoryAddRuleForm);
        await FollowChild<IFormControl, Submitted>(SettingsControls.MemoryAddFactForm);
        await FollowChild<IFormControl, Submitted>(SettingsControls.MemoryEditItemForm);
    }

    public Task<AppsSettingsState> ReadState() => Task.FromResult(State);

    [On] public Task OnSync(SettingsSubScreenSync sync) => Sync(sync.SubPage);
    [On] public Task OnNavigate(SettingsNavigate nav) => Publish(new SettingsSubScreenNavRequested(nav.Section, nav.SubPage, nav.Sheet));
    [On] public Task OnGoBack(SettingsGoBack _) => Publish(new SettingsSubScreenNavRequested(GoBack: true));

    public async Task<SettingsActionResult> Sync(string? subPage)
    {
        var apps = await TryListAppsAsync();
        var next = State with { Section = "apps", SubPage = subPage, Apps = apps, Error = null };
        if (string.IsNullOrWhiteSpace(subPage))
        {
            next = next with { Page = null, ToolQuery = "", DeployedUnits = await TryReadDeployedUnitsAsync() };
        }
        else if (IsBuiltInPage(subPage))
        {
            next = next with { Page = null, ToolQuery = "", MemoryEditingId = null };
            next = await LoadMemoryAsync(next);
        }
        else
        {
            var page = await TryReadPageAsync(subPage);
            if (!string.Equals(subPage, State.SubPage, StringComparison.Ordinal)) { next = next with { ToolQuery = "" }; }
            next = next with { Page = page };
            await FollowTogglesAsync(page);
        }

        await Show(next);
        return new SettingsActionResult(subPage is { Length: > 0 } ? $"Settings · Apps · {TitleOf(next, subPage)}" : "Settings · Apps");
    }

    // A button on an app's page: an action, or a toggle a client sent as a command.
    [On]
    public Task OnApply(SettingsAppSettingApply apply)
    {
        ArgumentNullException.ThrowIfNull(apply);
        return ApplyAsync(apply.App, new AppSettingChange(apply.RowId, apply.On));
    }

    [On]
    public Task OnToggled(Toggled toggled)
    {
        ArgumentNullException.ThrowIfNull(toggled);
        var key = SignalChild ?? "";
        if (!key.StartsWith(TogglePrefix, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(State.SubPage)) { return Task.CompletedTask; }
        var row = Uri.UnescapeDataString(key[TogglePrefix.Length..]);
        var current = State.Page?.Sections.SelectMany(static s => s.Rows).FirstOrDefault(r => string.Equals(r.Id, row, StringComparison.Ordinal));
        return current is { Kind: AppSettingRowKind.Toggle } && current.On != toggled.IsOn
            ? ApplyAsync(State.SubPage!, new AppSettingChange(row, toggled.IsOn))
            : Task.CompletedTask;
    }

    // The tool search filters as the person types: no submit button.
    [On]
    public Task OnFilter(SettingsAppFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return Show(State with { ToolQuery = filter.Value?.Trim() ?? "" });
    }

    // A tool's input schema opens under its row from a small link, one at a time.
    [On]
    public Task OnToggleSchema(SettingsAppToggleSchema toggle)
    {
        ArgumentNullException.ThrowIfNull(toggle);
        return Show(State with { OpenSchema = string.Equals(State.OpenSchema, toggle.RowId, StringComparison.Ordinal) ? null : toggle.RowId });
    }

    // ── Memory CRUD & Search ────────────────────────────────────────────────

    [On]
    public async Task OnMemorySearch(SettingsMemorySearch search)
    {
        ArgumentNullException.ThrowIfNull(search);
        var query = search.Value?.Trim() ?? "";
        var next = await LoadMemoryAsync(State with { MemoryQuery = query, MemoryNotice = null, Error = null });
        await Show(next);
    }

    [On]
    public Task OnMemorySetScope(SettingsMemorySetScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var normalized = string.IsNullOrWhiteSpace(scope.Scope) ? "all" : scope.Scope.Trim();
        return Show(State with { MemoryScope = normalized, MemoryEditingId = null, MemoryNotice = null, Error = null });
    }

    [On]
    public Task OnSelectionChanged(SelectionChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        return SignalChild == SettingsControls.MemoryScope
            ? OnMemorySetScope(new SettingsMemorySetScope(changed.Id))
            : Task.CompletedTask;
    }

    [On]
    public Task OnMemoryBeginEdit(SettingsMemoryBeginEdit edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        var id = string.IsNullOrWhiteSpace(edit.ItemId) ? null : edit.ItemId.Trim();
        return Show(State with { MemoryEditingId = string.Equals(State.MemoryEditingId, id, StringComparison.Ordinal) ? null : id, Error = null });
    }

    [On]
    public Task OnMemoryCancelEdit(SettingsMemoryCancelEdit _)
        => Show(State with { MemoryEditingId = null, Error = null });

    [On]
    public Task OnMemorySaveRule(SettingsMemorySaveRule req)
        => Report(SaveRuleAsync(req));

    [On]
    public Task OnMemorySaveFact(SettingsMemorySaveFact req)
        => Report(SaveFactAsync(req));

    [On]
    public Task OnMemoryDelete(SettingsMemoryDelete req)
        => Report(DeleteMemoryAsync(req));

    [On]
    public Task OnMemoryUndoDelete(SettingsMemoryUndoDelete _)
        => Report(UndoDeleteMemoryAsync());

    [On]
    public Task OnMemoryExport(SettingsMemoryExport _)
        => Report(ExportMemoryAsync());

    [On]
    public Task OnMemoryClearExport(SettingsMemoryClearExport _)
        => Show(State with { MemoryExportJson = null });

    [On]
    public Task OnMemoryClearInput(SettingsMemoryClearInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return Show(State with { MemoryClearConfirmation = input.Value ?? "" });
    }

    [On]
    public Task OnMemoryBulkClear(SettingsMemoryBulkClear req)
        => Report(BulkClearMemoryAsync(req));

    [On]
    public Task OnSubmitted(Submitted submitted)
    {
        ArgumentNullException.ThrowIfNull(submitted);
        string Val(string field) => submitted.Values.TryGetValue(field, out var v) ? v?.Trim() ?? "" : "";
        int IntVal(string field, int fallback)
            => int.TryParse(Val(field), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? Math.Clamp(parsed, 1, 10)
                : fallback;

        switch (SignalChild)
        {
            case SettingsControls.MemoryAddRuleForm:
                var ruleScope = Val("scope");
                return Report(SaveRuleAsync(new SettingsMemorySaveRule(
                    Val("subject"),
                    Val("ruleText"),
                    string.IsNullOrWhiteSpace(ruleScope) ? "owner" : ruleScope,
                    IntVal("importance", 9))));

            case SettingsControls.MemoryAddFactForm:
                return Report(SaveFactAsync(new SettingsMemorySaveFact(
                    Val("subject"),
                    Val("text"),
                    IntVal("importance", 5))));

            case SettingsControls.MemoryEditItemForm:
                var editId = State.MemoryEditingId;
                var editing = (State.MemoryItems ?? []).FirstOrDefault(i => string.Equals(i.Id, editId, StringComparison.Ordinal));
                if (editing is null)
                {
                    return Task.CompletedTask;
                }

                if (string.Equals(editing.Kind, "fact", StringComparison.OrdinalIgnoreCase))
                {
                    return Report(SaveFactAsync(new SettingsMemorySaveFact(
                        Val("subject"),
                        Val("text"),
                        IntVal("importance", editing.Importance),
                        ReplaceId: editing.Id)));
                }

                var updatedScope = Val("scope");
                return Report(SaveRuleAsync(new SettingsMemorySaveRule(
                    Val("subject"),
                    Val("text"),
                    string.IsNullOrWhiteSpace(updatedScope) ? editing.Scope : updatedScope,
                    IntVal("importance", editing.Importance),
                    ReplaceId: editing.Id)));

            default:
                return Task.CompletedTask;
        }
    }

    private async Task<SettingsActionResult> SaveRuleAsync(SettingsMemorySaveRule req)
    {
        ArgumentNullException.ThrowIfNull(req);
        if (Decision.Check(
                "memory-save-rule",
                SettingsRules.MemorySubjectRequiredRule(req.Subject),
                SettingsRules.MemoryTextRequiredRule(req.RuleText)) is { } refused)
        {
            await Show(State with { Error = string.Join(" ", refused.Rejection.Messages) });
            return SettingsActionResult.Refused(refused.Rejection);
        }

        if (Memory is not { } memory)
        {
            const string msg = "Memory service is unavailable in this host.";
            await Show(State with { Error = msg, MemoryAvailable = false });
            return new SettingsActionResult(msg);
        }

        var subject = req.Subject.Trim();
        var ruleText = req.RuleText.Trim();
        var scope = string.IsNullOrWhiteSpace(req.Scope) ? "owner" : req.Scope.Trim();
        var importance = Math.Clamp(req.Importance, 1, 10);

        if (!string.IsNullOrWhiteSpace(req.ReplaceId))
        {
            var existing = (State.MemoryItems ?? []).FirstOrDefault(i => string.Equals(i.Id, req.ReplaceId, StringComparison.Ordinal));
            if (existing is not null
                && (!string.Equals(existing.Subject, subject, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(existing.Scope, scope, StringComparison.OrdinalIgnoreCase)))
            {
                await memory.Delete(existing.Id);
            }
        }

        await memory.RememberRule(subject, ruleText, scope, importance);
        var next = await LoadMemoryAsync(State with
        {
            MemoryEditingId = null,
            Error = null,
            MemoryNotice = $"Saved rule '{subject}' under scope '{scope}'.",
        });
        await Show(next);
        return new SettingsActionResult(next.MemoryNotice!);
    }

    private async Task<SettingsActionResult> SaveFactAsync(SettingsMemorySaveFact req)
    {
        ArgumentNullException.ThrowIfNull(req);
        if (Decision.Check(
                "memory-save-fact",
                SettingsRules.MemorySubjectRequiredRule(req.Subject),
                SettingsRules.MemoryTextRequiredRule(req.Text)) is { } refused)
        {
            await Show(State with { Error = string.Join(" ", refused.Rejection.Messages) });
            return SettingsActionResult.Refused(refused.Rejection);
        }

        if (Memory is not { } memory)
        {
            const string msg = "Memory service is unavailable in this host.";
            await Show(State with { Error = msg, MemoryAvailable = false });
            return new SettingsActionResult(msg);
        }

        var subject = req.Subject.Trim();
        var text = req.Text.Trim();
        var importance = Math.Clamp(req.Importance, 1, 10);

        if (!string.IsNullOrWhiteSpace(req.ReplaceId))
        {
            await memory.Delete(req.ReplaceId.Trim());
        }

        await memory.RememberFact(subject, text, importance);
        var next = await LoadMemoryAsync(State with
        {
            MemoryEditingId = null,
            Error = null,
            MemoryNotice = $"Saved fact '{subject}'.",
        });
        await Show(next);
        return new SettingsActionResult(next.MemoryNotice!);
    }

    private async Task<SettingsActionResult> DeleteMemoryAsync(SettingsMemoryDelete req)
    {
        ArgumentNullException.ThrowIfNull(req);
        var itemId = req.ItemId?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(itemId))
        {
            return new SettingsActionResult("Specify a memory item id to delete.");
        }

        if (Memory is not { } memory)
        {
            const string msg = "Memory service is unavailable in this host.";
            await Show(State with { Error = msg, MemoryAvailable = false });
            return new SettingsActionResult(msg);
        }

        var existing = (State.MemoryItems ?? []).FirstOrDefault(i => string.Equals(i.Id, itemId, StringComparison.Ordinal));
        var deleted = await memory.Delete(itemId);
        if (!deleted)
        {
            var notFound = $"Memory item '{itemId}' was not found.";
            await Show(State with { MemoryNotice = notFound, Error = null });
            return new SettingsActionResult(notFound);
        }

        var undo = existing is null
            ? null
            : new MemoryUndoEntry(existing.Id, existing.Kind, existing.Scope, existing.Subject, existing.Text, existing.Importance, existing.Agent);
        var next = await LoadMemoryAsync(State with
        {
            MemoryEditingId = string.Equals(State.MemoryEditingId, itemId, StringComparison.Ordinal) ? null : State.MemoryEditingId,
            MemoryUndo = undo,
            Error = null,
            MemoryNotice = existing is null ? "Deleted memory item." : $"Deleted '{existing.Subject}'.",
        });
        await Show(next);
        return new SettingsActionResult(next.MemoryNotice!);
    }

    private async Task<SettingsActionResult> UndoDeleteMemoryAsync()
    {
        if (State.MemoryUndo is not { } undo)
        {
            return new SettingsActionResult("Nothing to undo.");
        }

        if (Memory is not { } memory)
        {
            const string msg = "Memory service is unavailable in this host.";
            await Show(State with { Error = msg, MemoryAvailable = false });
            return new SettingsActionResult(msg);
        }

        if (string.Equals(undo.Kind, "fact", StringComparison.OrdinalIgnoreCase))
        {
            await memory.RememberFact(undo.Subject, undo.Text, undo.Importance);
        }
        else if (string.Equals(undo.Kind, "episode", StringComparison.OrdinalIgnoreCase))
        {
            await memory.CaptureEpisode(string.IsNullOrWhiteSpace(undo.Agent) ? "owner" : undo.Agent, undo.Text, undo.Importance);
        }
        else
        {
            await memory.RememberRule(undo.Subject, undo.Text, string.IsNullOrWhiteSpace(undo.Scope) ? "owner" : undo.Scope, undo.Importance);
        }

        var next = await LoadMemoryAsync(State with
        {
            MemoryUndo = null,
            Error = null,
            MemoryNotice = $"Restored '{undo.Subject}'.",
        });
        await Show(next);
        return new SettingsActionResult(next.MemoryNotice!);
    }

    private async Task<SettingsActionResult> ExportMemoryAsync()
    {
        if (Memory is not { } memory)
        {
            const string msg = "Memory service is unavailable in this host.";
            await Show(State with { Error = msg, MemoryAvailable = false });
            return new SettingsActionResult(msg);
        }

        var snapshot = await memory.Export();
        var json = JsonSerializer.Serialize(snapshot, SettingsMemoryJson.Default.MemorySnapshot);
        var notice = $"Exported {snapshot.Notes.Length} rule(s), {snapshot.Facts.Length} fact(s), and {snapshot.Episodes.Length} episode(s).";
        await Show(State with
        {
            MemoryExportJson = json,
            MemoryNotice = notice,
            Error = null,
        });
        return new SettingsActionResult(notice);
    }

    private async Task<SettingsActionResult> BulkClearMemoryAsync(SettingsMemoryBulkClear req)
    {
        ArgumentNullException.ThrowIfNull(req);
        var confirmation = string.IsNullOrWhiteSpace(req.Confirmation) ? State.MemoryClearConfirmation : req.Confirmation;
        if (Decision.Check("memory-bulk-clear", SettingsRules.MemoryForgetConfirmationRule(confirmation)) is { } refused)
        {
            await Show(State with { Error = string.Join(" ", refused.Rejection.Messages) });
            return SettingsActionResult.Refused(refused.Rejection);
        }

        if (Memory is not { } memory)
        {
            const string msg = "Memory service is unavailable in this host.";
            await Show(State with { Error = msg, MemoryAvailable = false });
            return new SettingsActionResult(msg);
        }

        var snapshot = await memory.Read();
        var removed = 0;
        foreach (var id in snapshot.Notes.Select(static n => n.Id)
            .Concat(snapshot.Facts.Select(static f => f.Id))
            .Concat(snapshot.Episodes.Select(static e => e.Id))
            .Distinct(StringComparer.Ordinal))
        {
            if (await memory.Delete(id))
            {
                removed++;
            }
        }

        var next = await LoadMemoryAsync(State with
        {
            MemoryClearConfirmation = "",
            MemoryEditingId = null,
            MemoryUndo = null,
            MemoryExportJson = null,
            Error = null,
            MemoryNotice = $"Cleared {removed} memory item(s).",
        });
        await Show(next);
        return new SettingsActionResult(next.MemoryNotice!);
    }

    private async Task Report(Task<SettingsActionResult> action) => await Publish((await action).ToOutcome());

    private async Task<AppsSettingsState> LoadMemoryAsync(AppsSettingsState basis)
    {
        if (Memory is not { } memory)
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
                if (!string.IsNullOrWhiteSpace(note.Scope))
                {
                    scopes.Add(note.Scope);
                }

                allItems.Add(new MemoryEntryView(
                    note.Id,
                    note.Kind,
                    note.Scope,
                    note.Trust.ToString(),
                    note.Subject,
                    note.Body,
                    note.Importance,
                    note.RecordedAt));
            }

            foreach (var fact in facts)
            {
                allItems.Add(new MemoryEntryView(
                    fact.Id,
                    "fact",
                    "facts",
                    MemoryTrust.Owner.ToString(),
                    fact.Subject,
                    fact.Text,
                    fact.Importance,
                    fact.RecordedAt));
            }

            foreach (var episode in snapshot.Episodes)
            {
                allItems.Add(new MemoryEntryView(
                    episode.Id,
                    "episode",
                    "episodes",
                    MemoryTrust.Agent.ToString(),
                    episode.Agent,
                    episode.Summary,
                    episode.Importance,
                    episode.RecordedAt,
                    episode.Agent));
            }

            var query = basis.MemoryQuery.Trim();
            if (query.Length > 0)
            {
                var recalled = await memory.Recall(query, limit: 24);
                var hitOrder = new Dictionary<string, int>(StringComparer.Ordinal);
                for (var i = 0; i < recalled.Length; i++)
                {
                    hitOrder.TryAdd(recalled[i].Id, i);
                }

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
                allItems =
                [
                    .. allItems
                        .OrderByDescending(static item => item.Importance)
                        .ThenByDescending(static item => item.RecordedAt),
                ];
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

    private async Task ApplyAsync(string app, AppSettingChange change)
    {
        if (string.IsNullOrWhiteSpace(app)) { return; }
        var brain = ResolveBrainId(err => Log.LogDebug(err, "Settings brain id unavailable."));
        if (brain is not { } b) { return; }

        try
        {
            var page = await Brain.Get<IAppSettings>(IAppSettings.NeuronIdOf(b, app)).Apply(change);
            await FollowTogglesAsync(page);
            await Show(State with { Page = page, Error = null });
            await Publish(new SettingsSubScreenOutcome(page.Notice ?? $"Saved {TitleOf(State, app)} settings."));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogWarning(error, "Applying {Row} on {App}'s settings failed.", change.RowId, app);
            await Show(State with { Error = error.Message });
            await Publish(new SettingsSubScreenOutcome(error.Message));
        }
    }

    protected override Node Render(AppsSettingsState state) => AppsSettingsView.Render(
        state,
        ChildBuilders);

    // Ino's memory page is Settings' own page, not an app.
    internal static bool IsBuiltInPage(string subPage) => string.Equals(subPage, "memory", StringComparison.OrdinalIgnoreCase);

    internal static string TitleOf(AppsSettingsState state, string app)
        => state.Apps?.FirstOrDefault(a => string.Equals(a.Id, app, StringComparison.OrdinalIgnoreCase))?.Title ?? app;

    internal static string ToggleKey(string rowId) => TogglePrefix + Uri.EscapeDataString(rowId);

    private async Task FollowTogglesAsync(AppSettingsPage? page)
    {
        foreach (var row in page?.Sections.SelectMany(static s => s.Rows) ?? [])
        {
            if (row.Kind == AppSettingRowKind.Toggle) { await FollowChild<IToggleSwitchControl, Toggled>(ToggleKey(row.Id)); }
        }
    }

    private async Task<AppSettingsPage?> TryReadPageAsync(string app)
    {
        var brain = ResolveBrainId(err => Log.LogDebug(err, "Settings brain id unavailable."));
        if (brain is not { } b) { return null; }

        // An app without settings of its own has no app-settings neuron: its page is the frame alone.
        try { return await Brain.Get<IAppSettings>(IAppSettings.NeuronIdOf(b, app)).Read(); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.LogDebug(error, "{App} has no settings of its own.", app);
            return null;
        }
    }

    private async Task<AppTile[]> TryListAppsAsync()
    {
        try
        {
            if (InstalledApps is not { } installed) { return State.Apps ?? []; }
            var tiles = await installed.List();
            return [.. tiles.Where(static t => !ShippedApps.Services.Contains(t.Id)).OrderBy(static t => t.Title, StringComparer.OrdinalIgnoreCase)];
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "Installed apps optional."); return State.Apps ?? []; }
    }

    private async Task<string[]> TryReadDeployedUnitsAsync()
    {
        try
        {
            if (BehaviorHost is not { } host) { return State.DeployedUnits ?? []; }
            var mounted = await host.ListMounted();
            return [.. mounted.Select(m => m.ScriptId).Where(id => !string.IsNullOrWhiteSpace(id)).OrderBy(id => id, StringComparer.Ordinal)];
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "BehaviorHost optional."); return State.DeployedUnits ?? []; }
    }
}
