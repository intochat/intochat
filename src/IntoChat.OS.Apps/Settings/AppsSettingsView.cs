using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings;

// Draws Settings > Apps on the settings page anatomy: the list of installed apps, and one app's page (back link, title, one
// line, a status word, then the app's own sections as panels of setting rows, and About).
internal static class AppsSettingsView
{
    public static Node Render(AppsSettingsState state, Func<string, ToggleSwitchProps, Node> toggle)
    {
        if (string.Equals(state.SubPage, "memory", StringComparison.OrdinalIgnoreCase))
        {
            return SettingsPage(
                "apps-memory",
                "Ino's memory",
                [
                    SettingsSection("memory", "Memory",
                    [
                        SettingRow("store", "Recall", "Ino recalls the three most relevant past episodes on every turn."),
                        SettingRow("retention", "Deleting a memory", "Asks you first."),
                    ]),
                ],
                line: "What Ino remembers about you and your work.",
                backLabel: "Apps",
                back: Sends(new SettingsGoBack()));
        }

        return string.IsNullOrWhiteSpace(state.SubPage)
            ? RenderList(state)
            : RenderAppPage(state, state.SubPage!, toggle);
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
            meta: page?.Status is { Length: > 0 } status ? StatusWord(ToneOf(page.StatusTone), status) : null,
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

    private static StatusKind ToneOf(string tone) => tone switch
    {
        "ok" => StatusKind.Done,
        "working" => StatusKind.Working,
        "error" => StatusKind.Error,
        _ => StatusKind.Idle,
    };

    private static string KindOf(AppTile? tile) => tile?.Kind switch
    {
        null or "" => "App",
        "compiled" => "Built in",
        var kind => kind,
    };
}
