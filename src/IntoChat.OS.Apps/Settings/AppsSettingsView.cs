using System.Globalization;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings;

// Draws Settings > Apps on the settings page anatomy: the list of installed apps, Ino's Memory CRUD management page,
// and one app's page (back link, title, one line, a status word, then the app's own sections as panels of setting rows, and About).
internal static class AppsSettingsView
{
    public static Node Render(AppsSettingsState state, SettingsChildren children)
    {
        if (string.Equals(state.SubPage, "memory", StringComparison.OrdinalIgnoreCase))
        {
            return RenderMemoryPage(state, children);
        }

        return string.IsNullOrWhiteSpace(state.SubPage)
            ? RenderList(state)
            : RenderAppPage(state, state.SubPage!, children.ToggleSwitch);
    }

    private static Node RenderMemoryPage(AppsSettingsState state, SettingsChildren children)
    {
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

        var sections = new List<Node>();

        if (!string.IsNullOrWhiteSpace(state.Error))
        {
            sections.Add(Banner("Memory error", state.Error!, tone: "error"));
        }

        if (state.MemoryUndo is { } undo)
        {
            sections.Add(Banner(
                "Memory deleted",
                $"Removed '{undo.Subject}'.",
                tone: "info",
                action: PrimaryButton("Undo delete", "undo-2")
                    .Key("memory:undo-delete")
                    .Small()
                    .Sends(new SettingsMemoryUndoDelete())
                    .ToButton()));
        }
        else if (!string.IsNullOrWhiteSpace(state.MemoryNotice))
        {
            sections.Add(Banner("Memory updated", state.MemoryNotice!, tone: "done"));
        }

        if (!state.MemoryAvailable)
        {
            sections.Add(Banner("Memory unavailable", "The AI memory neuron is not active in this host.", tone: "warning"));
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

        sections.Add(SettingsSection("memory-filter", "Search & Scope",
        [
            SettingRow("memory:search", "Recall & filter",
                below: SearchField("Search memories (recall & lexical)…")
                    .Key("memory:search-field")
                    .NoLabel()
                    .Value(state.MemoryQuery)
                    .SendsOnChange(Sends(new SettingsMemorySearch()))),
            SettingRow("memory:scope-select", "Scope filter",
                below: VStack(Space.Sm)[
                    children.ComboBox(SettingsControls.MemoryScope, new ComboBoxProps(
                        "Scope",
                        scopeOptions,
                        AutomationName: "Memory scope filter",
                        SelectedId: selectedScope)),
                    HStack(Space.Xs, [.. scopePills])
                ]),
        ], trailing: Text($"{filtered.Length} of {allItems.Length}").Muted().Tabular().ToNode()));

        // 2. Stored Memories (Rules, Facts, Episodes) + inline edit + delete
        var itemRows = new List<Node>();
        if (filtered.Length == 0)
        {
            itemRows.Add(Empty(
                string.IsNullOrWhiteSpace(state.MemoryQuery) ? "No memories in this scope" : "No matching memories",
                string.IsNullOrWhiteSpace(state.MemoryQuery)
                    ? "Add a standing owner rule or durable fact below."
                    : $"Nothing matched '{state.MemoryQuery}'."));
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

                Node? editForm = isEditing
                    ? VStack(Space.Sm)[
                        children.Form(SettingsControls.MemoryEditItemForm, new FormProps(
                            string.Equals(item.Kind, "fact", StringComparison.OrdinalIgnoreCase)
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
                            AutomationName: $"Edit {item.Subject}")),
                        GhostButton("Cancel edit", "x")
                            .Key("memory:edit-cancel")
                            .Small()
                            .Sends(new SettingsMemoryCancelEdit())
                            .ToNode()
                    ].ToNode()
                    : null;

                itemRows.Add(SettingRow(
                    $"memory:item:{item.Id}",
                    item.Subject,
                    item.Text,
                    control: HStack(Space.Xs, [.. controls]),
                    below: editForm));
            }
        }

        sections.Add(SettingsSection("memory", "Memories", [.. itemRows],
            description: "Owner rules, durable facts, and recalled episodes stored locally for this brain"));

        // 3. Add standing OwnerRule & durable Fact
        sections.Add(SettingsSection("memory-add", "Remember new rule or fact",
        [
            SettingRow("memory:add-rule", "Standing owner rule", "Injected deterministically into matching scopes.",
                below: children.Form(SettingsControls.MemoryAddRuleForm, new FormProps(
                [
                    new FormInput("subject", "Subject", Placeholder: "e.g. Testing convention", MaxLength: 120),
                    new FormInput("ruleText", "Rule", FormFieldKind.Multiline, Placeholder: "Always verify with xUnit before opening a PR.", MaxLength: 2048),
                    new FormInput("scope", "Scope", Value: "owner", Placeholder: "owner, global, repo:name, experience:name", MaxLength: 120),
                    new FormInput("importance", "Importance (1-10)", FormFieldKind.Number, Value: "9", MaxLength: 4),
                ],
                "Add rule",
                AutomationName: "Add owner rule"))),
            SettingRow("memory:add-fact", "Durable fact", "Stored in the local knowledge graph.",
                below: children.Form(SettingsControls.MemoryAddFactForm, new FormProps(
                [
                    new FormInput("subject", "Subject", Placeholder: "e.g. Primary stack", MaxLength: 120),
                    new FormInput("text", "Fact", FormFieldKind.Multiline, Placeholder: "Uses .NET 10 and Orleans 9.", MaxLength: 2048),
                    new FormInput("importance", "Importance (1-10)", FormFieldKind.Number, Value: "5", MaxLength: 4),
                ],
                "Add fact",
                AutomationName: "Add fact"))),
        ]));

        // 4. Export & Bulk Clear (with typed "forget" guard)
        var manageRows = new List<Node>
        {
            SettingRow("memory:export-row", "JSON export", "Download or copy a complete snapshot of notes, facts, episodes, and graph edges.",
                control: HStack(Space.Xs)[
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
            manageRows.Add(CodeBlock("Exported memory JSON", state.MemoryExportJson, "json"));
        }

        var clearRule = SettingsRules.MemoryForgetConfirmationRule(state.MemoryClearConfirmation);
        manageRows.Add(SettingRow(
            "memory:bulk-clear-row",
            "Clear all memories",
            "Type \"forget\" to permanently delete all stored rules, facts, and episodes.",
            below: VStack(Space.Sm)[
                TextField("memory:clear-confirm-field", "Type forget to confirm")
                    .Key("memory:clear-confirm-input")
                    .Label("Confirmation")
                    .Value(state.MemoryClearConfirmation)
                    .SendsOnChange(Sends(new SettingsMemoryClearInput())),
                HStack(Space.Sm)[
                    DangerButton("Clear all memories", Icons.Trash2)
                        .Key("memory:bulk-clear")
                        .Small()
                        .Guard(clearRule)
                        .Sends(new SettingsMemoryBulkClear(state.MemoryClearConfirmation))
                ]
            ]));

        sections.Add(SettingsSection("memory-manage", "Export & Retention", [.. manageRows]));

        return SettingsPage(
            "apps-memory",
            "Ino's memory",
            [.. sections],
            line: "What Ino remembers about you and your work.",
            backLabel: "Apps",
            back: Sends(new SettingsGoBack()));
    }

    internal static MemoryEntryView[] FilterByScope(MemoryEntryView[] items, string scope)
    {
        var s = (scope ?? "all").Trim();
        if (s.Length == 0 || string.Equals(s, "all", StringComparison.OrdinalIgnoreCase))
        {
            return items;
        }

        if (string.Equals(s, "owner-rules", StringComparison.OrdinalIgnoreCase))
        {
            return [.. items.Where(static i =>
                !string.Equals(i.Kind, "fact", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(i.Kind, "episode", StringComparison.OrdinalIgnoreCase)
                && (string.Equals(i.Trust, "Owner", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(i.Kind, "rule", StringComparison.OrdinalIgnoreCase)))];
        }

        if (string.Equals(s, "facts", StringComparison.OrdinalIgnoreCase))
        {
            return [.. items.Where(static i => string.Equals(i.Kind, "fact", StringComparison.OrdinalIgnoreCase))];
        }

        if (string.Equals(s, "episodes", StringComparison.OrdinalIgnoreCase))
        {
            return [.. items.Where(static i => string.Equals(i.Kind, "episode", StringComparison.OrdinalIgnoreCase))];
        }

        if (string.Equals(s, "experience:*", StringComparison.OrdinalIgnoreCase)
            || string.Equals(s, "experience", StringComparison.OrdinalIgnoreCase))
        {
            return [.. items.Where(static i => i.Scope.StartsWith("experience:", StringComparison.OrdinalIgnoreCase))];
        }

        if (string.Equals(s, "repo:*", StringComparison.OrdinalIgnoreCase)
            || string.Equals(s, "repo", StringComparison.OrdinalIgnoreCase))
        {
            return [.. items.Where(static i => i.Scope.StartsWith("repo:", StringComparison.OrdinalIgnoreCase))];
        }

        return [.. items.Where(i => string.Equals(i.Scope, s, StringComparison.OrdinalIgnoreCase))];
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

    private static Node RenderList(AppsSettingsState state)
    {
        var apps = state.Apps ?? [];
        Node[] rows =
        [
            .. apps.Select(app => (Node)SettingRow(
                $"apps:page-{app.Id}",
                app.Title,
                string.IsNullOrWhiteSpace(app.Description) ? null : app.Description,
                control: GhostButton("Settings", "chevron-right")
                    .Key($"apps:open-page-{app.Id}")
                    .Small()
                    .Sends(new SettingsNavigate("apps", app.Id)),
                icon: string.IsNullOrWhiteSpace(app.Icon) ? "layout-grid" : app.Icon)),
        ];

        Node[] units =
        [
            .. (state.DeployedUnits ?? []).Select((alias, idx) => (Node)SettingRow(
                $"inspect-unit-{idx}-{alias}",
                alias,
                control: GhostButton("Open", "chevron-right")
                    .Key($"inspect-unit-{idx}-{alias}-open")
                    .Small()
                    .Sends(new SettingsNavigate("apps", alias)),
                icon: "cpu")),
        ];

        return SettingsPage(
            "apps",
            "Apps",
            [
                SettingsSection("installed", "Installed", rows.Length > 0 ? rows : [SettingRow("none", "No apps are installed yet.")],
                    trailing: Text($"{apps.Length}").Muted().Tabular()),
                SettingsSection("ino", "Ino",
                [
                    SettingRow("memory", "Ino's memory", "What Ino remembers about you and your work.",
                        control: GhostButton("Open", "chevron-right").Key("apps:inspect-memory").Small().Sends(new SettingsNavigate("apps", "memory"))),
                    SettingRow("install-link", "Install from a link", "Add an app someone shared with you.",
                        control: GhostButton("Install", "package-plus").Key("apps:install-link").Small().Sends(new SettingsNavigate("apps", "", "install-link"))),
                ]),
                SettingsSection("units", "Your synapse units", units.Length > 0 ? units : [SettingRow("no-units", "None yet", "Units you make with Ino show here.")]),
            ],
            line: "Every app has a page here: what it is, and what Ino may do with it.");
    }

    private static Node RenderAppPage(AppsSettingsState state, string appId, Func<string, ToggleSwitchProps, Node> toggle)
    {
        var tile = state.Apps?.FirstOrDefault(a => string.Equals(a.Id, appId, StringComparison.OrdinalIgnoreCase));
        var title = tile?.Title ?? appId;
        var page = state.Page;

        var sections = new List<Node>();
        if (page?.Notice is { Length: > 0 } notice) { sections.Add(Banner(title, notice)); }
        if (state.Error is { Length: > 0 } error) { sections.Add(Banner("Could not save", error, tone: "error")); }
        foreach (var section in page?.Sections ?? [])
        {
            sections.Add(RenderSection(state, appId, section, toggle));
        }

        sections.Add(SettingsSection("about", "About",
        [
            SettingRow("kind", "Kind", KindOf(tile)),
            SettingRow("app", "App", appId),
        ]));

        return SettingsPage(
            $"apps-{appId}",
            title,
            [.. sections],
            line: tile?.Description,
            backLabel: "Apps",
            back: Sends(new SettingsGoBack()),
            meta: page?.Status is { Length: > 0 } status ? new Badge(status, page.StatusTone) { Word = true } : null,
            trailing: Button("Open app", "external-link")
                .Key($"apps:open-{appId}")
                .Small()
                .WithIntent(IntentKind.OpenWindow, $"os://window/open?app={Uri.EscapeDataString(appId)}")
                .ToNode());
    }

    private static Node RenderSection(AppsSettingsState state, string appId, AppSettingsSection section, Func<string, ToggleSwitchProps, Node> toggle)
    {
        var query = section.Searchable ? state.ToolQuery.Trim() : "";
        var rows = new List<Node>();
        if (section.Searchable)
        {
            var count = section.Rows.Count(static r => r.Kind == AppSettingRowKind.Toggle);
            // The field takes the row's full width; a label beside it would leave the field no room.
            rows.Add(SettingRow(
                $"{section.Id}:search",
                "Find a tool",
                below: SearchField($"Search {count} tools…")
                    .Key($"apps:{appId}:search")
                    .NoLabel()
                    .Value(state.ToolQuery)
                    .SendsOnChange(Sends(new SettingsAppFilter()))));
        }

        var actions = new List<Node>();
        foreach (var row in section.Rows)
        {
            if (row.Kind is AppSettingRowKind.Action or AppSettingRowKind.Danger)
            {
                actions.Add(ActionButton(appId, row));
                continue;
            }

            if (query.Length > 0 && row.Kind == AppSettingRowKind.Toggle
                && !row.Label.Contains(query, StringComparison.OrdinalIgnoreCase)
                && !(row.Detail?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
            {
                continue;
            }

            rows.Add(RenderRow(state, appId, row, toggle));
        }

        if (actions.Count > 0)
        {
            rows.Add(SettingRow($"{section.Id}:actions", section.Rows.Any(static r => r.Kind == AppSettingRowKind.Danger) ? "Manage" : "Actions",
                control: HStack(Space.Sm, [.. actions])));
        }

        return SettingsSection(section.Id, CleanTitle(section.Title), [.. rows],
            trailing: section.Searchable ? Text(CountOf(section.Title)).Muted().Tabular().ToNode() : null,
            description: section.Description);
    }

    private static Node RenderRow(AppsSettingsState state, string appId, AppSettingRow row, Func<string, ToggleSwitchProps, Node> toggle)
    {
        switch (row.Kind)
        {
            case AppSettingRowKind.Toggle:
                var (summary, schema) = SplitDetail(row.Detail);
                var open = schema is not null && string.Equals(state.OpenSchema, row.Id, StringComparison.Ordinal);
                var tag = row.Value switch { "reads" => "Reads", "changes" => "Changes", _ => null };
                return SettingRow(
                    $"apps:{appId}:{row.Id}",
                    row.Label,
                    summary,
                    control: HStack(Space.Sm)[
                        schema is null
                            ? null
                            : GhostButton(open ? "Hide input" : "Show input", "braces")
                                .Key($"apps:{appId}:{row.Id}:schema")
                                .Small()
                                .Sends(new SettingsAppToggleSchema(row.Id))
                                .ToNode(),
                        toggle(AppsSettings.ToggleKey(row.Id), new ToggleSwitchProps("", IsEnabled: row.Enabled, AutomationName: row.Label, IsOn: row.On))
                    ],
                    below: open ? Text(schema!).Mono().ToNode() : null,
                    tag: tag);

            case AppSettingRowKind.Link:
                return SettingRow(
                    $"apps:{appId}:{row.Id}",
                    row.Label,
                    control: GhostButton(row.Value ?? row.Label, "chevron-right")
                        .Key($"apps:{appId}:{row.Id}")
                        .Small()
                        .WithIntent(IntentKind.OpenWindow, row.Link ?? ""));

            default:
                return SettingRow($"apps:{appId}:{row.Id}", row.Label, row.Value);
        }
    }

    private static Node ActionButton(string appId, AppSettingRow row) => (row.Kind == AppSettingRowKind.Danger ? DangerButton(row.Label, "unplug") : Button(row.Label, row.Id == "probe" ? "refresh-cw" : null))
        .Key($"apps:{appId}:{row.Id}")
        .Small()
        .Disabled(!row.Enabled)
        .Sends(new SettingsAppSettingApply(appId, row.Id))
        .ToNode();

    // "MCP tools · 6 of 6 on" reads as the label "MCP tools" with "6 of 6 on" at its right.
    internal static string CleanTitle(string title) => title.Split(" · ", 2)[0];

    private static string CountOf(string title) => title.Split(" · ", 2) is [_, var count] ? count : "";

    // A tool's detail is its description, then a blank line and its input schema.
    internal static (string? Summary, string? More) SplitDetail(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail)) { return (null, null); }
        var split = detail.IndexOf("\n\n", StringComparison.Ordinal);
        return split < 0 ? (detail, null) : (detail[..split], detail[(split + 2)..].Replace("Input schema: ", "", StringComparison.Ordinal));
    }

    private static string KindOf(AppTile? tile) => tile?.Kind switch
    {
        null or "" => "App",
        "compiled" => "Built in",
        var kind => kind,
    };
}
