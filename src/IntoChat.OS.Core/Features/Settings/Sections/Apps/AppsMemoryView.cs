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

        var ruleCount = allItems.Count(static i => !string.Equals(i.Kind, "fact", StringComparison.OrdinalIgnoreCase) && !string.Equals(i.Kind, "episode", StringComparison.OrdinalIgnoreCase));
        var factCount = allItems.Count(static i => string.Equals(i.Kind, "fact", StringComparison.OrdinalIgnoreCase));
        leading.Add(new SettingsCustomField(_ => Grid(3, Space.Sm)[
            MetricTile("memory-total", "settings", "Total Memories", $"{allItems.Length}", delta: $"{filtered.Length} visible", deltaTone: "neutral", statusLabel: state.MemoryAvailable ? "Online" : "Offline", statusTone: state.MemoryAvailable ? "done" : "working"),
            MetricTile("memory-rules", "settings", "Owner Rules", $"{ruleCount}", delta: "Standing policies", deltaTone: "done", statusLabel: "Deterministic", statusTone: "done"),
            MetricTile("memory-facts", "settings", "Facts", $"{factCount}", delta: "Knowledge graph", deltaTone: "accent", statusLabel: "Indexed", statusTone: "accent")
        ]));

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
                Custom: new SettingsCustomField(ctx => CodeFeatureBlock("Exported memory JSON", ctx.App.Apps.MemoryExportJson ?? "", "json", maxHeight: 300))));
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
