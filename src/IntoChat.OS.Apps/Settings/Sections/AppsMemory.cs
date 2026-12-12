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

/// <summary>Ino's memory page: search, edit, delete, export and clear what the brain remembers.</summary>
internal static class AppsMemory
{
    public static SettingsPageModel Page(SettingsContext context)
    {
        var state = context.App.Apps;
        var allItems = state.MemoryItems ?? [];
        var filtered = FilterByScope(allItems, state.MemoryScope);
        var discoveredScopes = state.MemoryScopes ?? [];

        var scopeOptions = new List<ComboBoxOption>
        {
            new("all", "All scopes"),
            new("owner-rules", "Owner rules"),
            new("facts", "Facts"),
            new("episodes", "Episodes"),
            new("experience:*", "All experiences (experience:*)"),
            new("repo:*", "All repositories (repo:*)"),
        };
        foreach (var scope in discoveredScopes)
        {
            if (scopeOptions.All(o => !string.Equals(o.Id, scope, StringComparison.OrdinalIgnoreCase)))
            {
                scopeOptions.Add(new ComboBoxOption(scope, scope));
            }
        }

        var selectedScope = scopeOptions.Any(o => string.Equals(o.Id, state.MemoryScope, StringComparison.OrdinalIgnoreCase))
            ? state.MemoryScope
            : "all";

        var leading = new List<SettingsCustomField>();
        if (!string.IsNullOrWhiteSpace(state.Error))
        {
            leading.Add(new SettingsCustomField(ctx => Banner("Memory error", ctx.App.Apps.Error ?? "", tone: "error")));
        }
        if (state.MemoryUndo is { } undo)
        {
            leading.Add(new SettingsCustomField(ctx => Banner(
                "Memory deleted",
                $"Removed '{undo.Subject}'.",
                tone: "info",
                action: PrimaryButton("Undo delete", "undo-2")
                    .Key("memory:undo-delete")
                    .Small()
                    .Sends(new SettingsMemoryUndoDelete())
                    .ToButton())));
        }
        else if (!string.IsNullOrWhiteSpace(state.MemoryNotice))
        {
            leading.Add(new SettingsCustomField(ctx => Banner("Memory updated", ctx.App.Apps.MemoryNotice ?? "", tone: "done")));
        }
        if (!state.MemoryAvailable)
        {
            leading.Add(new SettingsCustomField(_ => Banner("Memory unavailable", "The AI memory neuron is not active in this host.", tone: "warning")));
        }

        // 1. Search & Scope Filter
        var scopePills = new List<Node>
        {
            ScopePill("all", "All", selectedScope),
            ScopePill("owner-rules", "OwnerRules", selectedScope),
            ScopePill("facts", "Facts", selectedScope),
            ScopePill("episodes", "Episodes", selectedScope),
            ScopePill("experience:*", "experience:*", selectedScope),
            ScopePill("repo:*", "Per-Repo", selectedScope),
        };
        foreach (var extra in discoveredScopes
            .Where(static s => s.StartsWith("experience:", StringComparison.OrdinalIgnoreCase)
                || s.StartsWith("repo:", StringComparison.OrdinalIgnoreCase))
            .Take(6))
        {
            scopePills.Add(ScopePill(extra, extra, selectedScope));
        }

        var filterGroup = new SettingsGroupModel("memory-filter", "Search & Scope",
        [
            new SettingsRowModel("memory:search", "Recall & filter",
                Below: _ => SearchField("Search memories (recall & lexical)…")
                    .Key("memory:search-field")
                    .NoLabel()
                    .Value(state.MemoryQuery)
                    .SendsOnChange(Sends(new SettingsMemorySearch()))),
            new SettingsRowModel("memory:scope-select", "Scope filter",
                Below: ctx => VStack(Space.Sm)[
                    ctx.Children.ComboBox(SettingsControls.MemoryScope, new ComboBoxProps(
                        "Scope",
                        scopeOptions,
                        AutomationName: "Memory scope filter",
                        SelectedId: selectedScope)),
                    HStack(Space.Xs, [.. scopePills])
                ]),
        ], Trailing: _ => Text($"{filtered.Length} of {allItems.Length}").Muted().Tabular().ToNode());

        // 2. Stored Memories (Rules, Facts, Episodes) + inline edit + delete
        var itemRows = new List<SettingsRowModel>();
        if (filtered.Length == 0)
        {
            itemRows.Add(new SettingsRowModel("memory:none", "No memories",
                Custom: new SettingsCustomField(ctx => Empty(
                    string.IsNullOrWhiteSpace(ctx.App.Apps.MemoryQuery) ? "No memories in this scope" : "No matching memories",
                    string.IsNullOrWhiteSpace(ctx.App.Apps.MemoryQuery)
                        ? "Add a standing owner rule or durable fact below."
                        : $"Nothing matched '{ctx.App.Apps.MemoryQuery}'."))));
        }
        else
        {
            foreach (var item in filtered)
            {
                var canEdit = !string.Equals(item.Kind, "episode", StringComparison.OrdinalIgnoreCase);
                var isEditing = canEdit && string.Equals(state.MemoryEditingId, item.Id, StringComparison.Ordinal);

                var controls = new List<Node?>
                {
                    StatusPill(
                        string.Equals(item.Trust, "Owner", StringComparison.OrdinalIgnoreCase) ? StatusKind.Done : StatusKind.Idle,
                        $"{item.Kind} · {item.Scope} · p{item.Importance.ToString(CultureInfo.InvariantCulture)}"),
                    canEdit
                        ? GhostButton(isEditing ? "Close" : "Edit", "pencil")
                            .Key($"memory:edit:{item.Id}")
                            .Small()
                            .Sends(new SettingsMemoryBeginEdit(item.Id))
                            .ToNode()
                        : null,
                    DangerButton("Delete", Icons.Trash2)
                        .Key($"memory:delete:{item.Id}")
                        .Small()
                        .Sends(new SettingsMemoryDelete(item.Id))
                        .ToNode(),
                };

                itemRows.Add(new SettingsRowModel(
                    $"memory:item:{item.Id}",
                    item.Subject,
                    item.Text,
                    Control: _ => HStack(Space.Xs, [.. controls]),
                    Below: isEditing ? ctx => EditForm(ctx, item) : null));
            }
        }

        var groups = new List<SettingsGroupModel>
        {
            filterGroup,
            new SettingsGroupModel("memory", "Memories", itemRows,
                Description: "Owner rules, durable facts, and recalled episodes stored locally for this brain"),
            // 3. Add standing OwnerRule & durable Fact
            new SettingsGroupModel("memory-add", "Remember new rule or fact",
            [
                new SettingsRowModel("memory:add-rule", "Standing owner rule", "Injected deterministically into matching scopes.",
                    Below: ctx => ctx.Children.Form(SettingsControls.MemoryAddRuleForm, new FormProps(
                    [
                        new FormInput("subject", "Subject", Placeholder: "e.g. Testing convention", MaxLength: 120),
                        new FormInput("ruleText", "Rule", FormFieldKind.Multiline, Placeholder: "Always verify with xUnit before opening a PR.", MaxLength: 2048),
                        new FormInput("scope", "Scope", Value: "owner", Placeholder: "owner, global, repo:name, experience:name", MaxLength: 120),
                        new FormInput("importance", "Importance (1-10)", FormFieldKind.Number, Value: "9", MaxLength: 4),
                    ],
                    "Add rule",
                    AutomationName: "Add owner rule",
                    OnSubmit: Sends(new SettingsSubmitForm(SettingsControls.MemoryAddRuleForm))))),
                new SettingsRowModel("memory:add-fact", "Durable fact", "Stored in the local knowledge graph.",
                    Below: ctx => ctx.Children.Form(SettingsControls.MemoryAddFactForm, new FormProps(
                    [
                        new FormInput("subject", "Subject", Placeholder: "e.g. Primary stack", MaxLength: 120),
                        new FormInput("text", "Fact", FormFieldKind.Multiline, Placeholder: "Uses .NET 10 and Orleans 9.", MaxLength: 2048),
                        new FormInput("importance", "Importance (1-10)", FormFieldKind.Number, Value: "5", MaxLength: 4),
                    ],
                    "Add fact",
                    AutomationName: "Add fact",
                    OnSubmit: Sends(new SettingsSubmitForm(SettingsControls.MemoryAddFactForm))))),
            ]),
        };

        // 4. Export & Bulk Clear (with typed "forget" guard)
        var manageRows = new List<SettingsRowModel>
        {
            new("memory:export-row", "JSON export", "Download or copy a complete snapshot of notes, facts, episodes, and graph edges.",
                Control: _ => HStack(Space.Xs)[
                    PrimaryButton("Export JSON", "download")
                        .Key("memory:export")
                        .Small()
                        .Sends(new SettingsMemoryExport())
                        .ToNode(),
                    !string.IsNullOrWhiteSpace(state.MemoryExportJson)
                        ? GhostButton("Hide JSON", "x")
                            .Key("memory:clear-export")
                            .Small()
                            .Sends(new SettingsMemoryClearExport())
                            .ToNode()
                        : null
                ]),
        };
        if (!string.IsNullOrWhiteSpace(state.MemoryExportJson))
        {
            manageRows.Add(new SettingsRowModel("memory:export-json", "Exported memory JSON",
                Custom: new SettingsCustomField(ctx => CodeBlock("Exported memory JSON", ctx.App.Apps.MemoryExportJson ?? "", "json"))));
        }

        manageRows.Add(new SettingsRowModel(
            "memory:bulk-clear-row",
            "Clear all memories",
            "Type \"forget\" to permanently delete all stored rules, facts, and episodes.",
            Below: ctx => VStack(Space.Sm)[
                TextField("memory:clear-confirm-field", "Type forget to confirm")
                    .Key("memory:clear-confirm-input")
                    .Label("Confirmation")
                    .Value(ctx.App.Apps.MemoryClearConfirmation)
                    .SendsOnChange(Sends(new SettingsMemoryClearInput())),
                HStack(Space.Sm)[
                    DangerPrimaryButton("Clear all memories", Icons.Trash2)
                        .Key("memory:bulk-clear")
                        .Small()
                        .Guard(SettingsRules.MemoryForgetConfirmationRule(ctx.App.Apps.MemoryClearConfirmation))
                        .Sends(new SettingsMemoryBulkClear(ctx.App.Apps.MemoryClearConfirmation))
                ]
            ]));
        groups.Add(new SettingsGroupModel("memory-manage", "Export & Retention", manageRows));

        return new SettingsPageModel(
            "apps-memory",
            "Ino's memory",
            "What Ino remembers about you and your work.",
            groups,
            BackLabel: "Apps",
            Back: _ => Sends(new SettingsGoBack()),
            Leading: leading);
    }

    private static Node EditForm(SettingsContext context, MemoryEntryView item)
    {
        var isFact = string.Equals(item.Kind, "fact", StringComparison.OrdinalIgnoreCase);
        return VStack(Space.Sm)[
            context.Children.Form(SettingsControls.MemoryEditItemForm, new FormProps(
                isFact
                    ? [
                        new FormInput("subject", "Subject", Value: item.Subject, MaxLength: 120),
                        new FormInput("text", "Fact", FormFieldKind.Multiline, Value: item.Text, MaxLength: 2048),
                        new FormInput("importance", "Importance (1-10)", FormFieldKind.Number, Value: item.Importance.ToString(CultureInfo.InvariantCulture), MaxLength: 4),
                      ]
                    : [
                        new FormInput("subject", "Subject", Value: item.Subject, MaxLength: 120),
                        new FormInput("text", "Rule", FormFieldKind.Multiline, Value: item.Text, MaxLength: 2048),
                        new FormInput("scope", "Scope", Value: item.Scope, Placeholder: "owner, global, repo:name, experience:name", MaxLength: 120),
                        new FormInput("importance", "Importance (1-10)", FormFieldKind.Number, Value: item.Importance.ToString(CultureInfo.InvariantCulture), MaxLength: 4),
                      ],
                "Save changes",
                AutomationName: $"Edit {item.Subject}",
                OnSubmit: Sends(new SettingsSubmitForm(SettingsControls.MemoryEditItemForm)))),
            GhostButton("Cancel edit", "x")
                .Key("memory:edit-cancel")
                .Small()
                .Sends(new SettingsMemoryCancelEdit())
                .ToNode()
        ];
    }

    private static Node ScopePill(string scopeId, string label, string activeScope)
    {
        var selected = string.Equals(scopeId, activeScope, StringComparison.OrdinalIgnoreCase);
        return (selected ? PrimaryButton(label) : GhostButton(label))
            .Key($"memory:scope:{scopeId}")
            .Small()
            .Style(OsMixStyles.FilterPill(selected))
            .Sends(new SettingsMemorySetScope(scopeId))
            .ToNode();
    }

    internal static MemoryEntryView[] FilterByScope(MemoryEntryView[] items, string scope)
    {
        var s = (scope ?? "all").Trim();
        return s.ToLowerInvariant() switch
        {
            "" or "all" => items,
            "owner-rules" => [.. items.Where(static i =>
                !string.Equals(i.Kind, "fact", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(i.Kind, "episode", StringComparison.OrdinalIgnoreCase)
                && (string.Equals(i.Trust, "Owner", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(i.Kind, "rule", StringComparison.OrdinalIgnoreCase)))],
            "facts" => [.. items.Where(static i => string.Equals(i.Kind, "fact", StringComparison.OrdinalIgnoreCase))],
            "episodes" => [.. items.Where(static i => string.Equals(i.Kind, "episode", StringComparison.OrdinalIgnoreCase))],
            "experience:*" or "experience" => [.. items.Where(static i => i.Scope.StartsWith("experience:", StringComparison.OrdinalIgnoreCase))],
            "repo:*" or "repo" => [.. items.Where(static i => i.Scope.StartsWith("repo:", StringComparison.OrdinalIgnoreCase))],
            _ => [.. items.Where(i => string.Equals(i.Scope, s, StringComparison.OrdinalIgnoreCase))],
        };
    }
}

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
