using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings;

// Draws Settings > Apps: the list of installed apps, and one app's page (header, the app's own sections, About).
internal static class AppsSettingsView
{
    public static Node Render(
        AppsSettingsState state,
        Func<string, ToggleSwitchProps, Node> toggle,
        Func<string, ExpanderProps, Node> expander,
        Func<string, FormProps, Node> form)
    {
        if (string.Equals(state.SubPage, "memory", StringComparison.OrdinalIgnoreCase))
        {
            return SettingsViewRenderer.DetailSubPage(
                "Apps / MemoryPage",
                "MemoryPage · Ino Episodic & Semantic Memory",
                "Ino Memory Store · Inspect and manage facts recalled by neuron://local/memory.",
                [
                    ["Neuron URI", "neuron://local/memory"],
                    ["Store", "Ino Memory Store"],
                    ["Status", "Active · Recall top-3 episodes per turn"],
                    ["Retention policy", "Gate 2.0 ApprovalCard required for deletion"],
                ],
                "back-to-apps",
                "Back to Apps");
        }

        return string.IsNullOrWhiteSpace(state.SubPage)
            ? RenderList(state)
            : RenderAppPage(state, state.SubPage!, toggle, expander, form);
    }

    private static Node RenderList(AppsSettingsState state)
    {
        var apps = state.Apps ?? [];
        var appItems = apps
            .Select(app => (Node)NavItem(
                $"apps:page-{app.Id}",
                app.Title,
                string.IsNullOrWhiteSpace(app.Icon) ? "layout-grid" : app.Icon!,
                $"navigate:apps/{app.Id}",
                command: Sends(new SettingsNavigate("apps", app.Id))))
            .ToArray();

        var unitButtons = (state.DeployedUnits ?? [])
            .Select((alias, idx) => Button($"Unit · {alias}", "cpu")
                .Key($"inspect-unit-{idx}-{alias}")
                .Small()
                .Sends(new SettingsNavigate("apps", alias))
                .ToNode())
            .ToArray();

        return Surface(SurfaceKind.Elevated, "Apps", "Every installed app has a page here: what it is, and what Ino may do with it")
            .Style(OsMixStyles.Surface(SurfaceKind.Elevated))[
            VStack(Space.Md)[
                HStack(Space.Sm)[
                    StatusPill(StatusKind.Idle, $"{apps.Length} installed app(s)"),
                    StatusPill(StatusKind.Idle, $"{(state.DeployedUnits ?? []).Length} deployed unit(s)")
                ],
                appItems.Length > 0
                    ? VStack(Space.Xxs, appItems).ToNode()
                    : MutedText("No apps are installed yet.").ToNode(),
                HStack(Space.Sm)[
                    Button("Ino memory", "brain")
                        .Key("apps:inspect-memory")
                        .Small()
                        .Sends(new SettingsNavigate("apps", "memory")),
                    Button("Install from link", "package-plus")
                        .Key("apps:install-link")
                        .Small()
                        .Sends(new SettingsNavigate("apps", "", "install-link"))
                ],
                unitButtons.Length > 0
                    ? HStack(Space.Sm, unitButtons).ToNode()
                    : MutedText("No custom Synapse units deployed yet.").ToNode()
            ]
        ];
    }

    private static Node RenderAppPage(
        AppsSettingsState state,
        string appId,
        Func<string, ToggleSwitchProps, Node> toggle,
        Func<string, ExpanderProps, Node> expander,
        Func<string, FormProps, Node> form)
    {
        var tile = state.Apps?.FirstOrDefault(a => string.Equals(a.Id, appId, StringComparison.OrdinalIgnoreCase));
        var title = tile?.Title ?? appId;
        var page = state.Page;

        var header = HStack(Space.Sm)[
            VStack(Space.Xxs)[
                Heading(title, 3),
                HStack(Space.Xs)[
                    page?.Status is { Length: > 0 } status ? StatusPill(ToneOf(page.StatusTone), status) : null
                ]
            ],
            FlexSpacer(),
            Button("Open app", "external-link")
                .Key($"apps:open-{appId}")
                .Small()
                .WithIntent(IntentKind.OpenWindow, $"os://window/open?app={Uri.EscapeDataString(appId)}")
        ];

        var children = new List<Node?>
        {
            header,
            page?.Notice is { Length: > 0 } notice ? Banner(title, notice) : null,
            state.Error is { Length: > 0 } error ? Banner("Could not save", error, tone: "error") : null,
        };

        foreach (var section in page?.Sections ?? [])
        {
            children.Add(RenderSection(state, appId, section, toggle, expander, form));
        }

        children.Add(Card("About", "")
            .Style(OsMixStyles.Card())[
            VStack(Space.Xs)[
                InfoRow("Kind", KindOf(tile)),
                InfoRow("App", appId),
                tile?.Description is { Length: > 0 } description ? InfoRow("What it does", description) : null
            ]
        ]);

        children.Add(HStack(Space.Sm)[
            Button("Back to Apps", "arrow-left")
                .Key("back-to-apps")
                .Small()
                .Sends(new SettingsGoBack())
        ]);

        return Surface(SurfaceKind.Elevated, $"Apps / {title}", $"Settings › Apps › {title}")
            .Style(OsMixStyles.Surface(SurfaceKind.Elevated))[VStack(Space.Md, children.ToArray())];
    }

    private static Node RenderSection(
        AppsSettingsState state,
        string appId,
        AppSettingsSection section,
        Func<string, ToggleSwitchProps, Node> toggle,
        Func<string, ExpanderProps, Node> expander,
        Func<string, FormProps, Node> form)
    {
        var query = section.Searchable ? state.ToolQuery.Trim() : "";
        var rows = section.Rows
            .Where(row => query.Length == 0
                || row.Kind != AppSettingRowKind.Toggle
                || row.Label.Contains(query, StringComparison.OrdinalIgnoreCase)
                || (row.Detail?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
            .Select(row => RenderRow(appId, row, toggle, expander))
            .ToArray();

        return Card(section.Title, section.Description ?? "")
            .Style(OsMixStyles.Card())[
            VStack(Space.Xs)[
                section.Searchable
                    ? form(AppsSettings.SearchKey, new FormProps(
                        [new FormInput("query", "Search tools", Value: state.ToolQuery, Placeholder: $"Search {section.Rows.Count(static r => r.Kind == AppSettingRowKind.Toggle)} tools…", MaxLength: 80)],
                        "Search",
                        AutomationName: $"Search {section.Title}"))
                    : null,
                rows.Length > 0 ? VStack(Space.Xs, rows).ToNode() : MutedText($"Nothing matches '{query}'.").ToNode()
            ]
        ];
    }

    private static Node RenderRow(
        string appId,
        AppSettingRow row,
        Func<string, ToggleSwitchProps, Node> toggle,
        Func<string, ExpanderProps, Node> expander)
    {
        switch (row.Kind)
        {
            case AppSettingRowKind.Toggle:
                var (summary, more) = SplitDetail(row.Detail);
                return VStack(Space.Xxs)[
                    HStack(Space.Sm)[
                        VStack(Space.Xxs)[
                            Text(row.Label).Mono(row.Value is "reads" or "changes").Strong(),
                            summary is { Length: > 0 } ? MutedText(summary).ToNode() : null
                        ],
                        FlexSpacer(),
                        row.Value is "reads" or "changes" ? StatusPill(row.Value == "reads" ? StatusKind.Idle : StatusKind.NeedsYou, row.Value) : null,
                        toggle(AppsSettings.ToggleKey(row.Id), new ToggleSwitchProps(row.Label, IsEnabled: row.Enabled, AutomationName: row.Label, IsOn: row.On))
                    ],
                    more is { Length: > 0 }
                        ? expander(AppsSettings.DetailKey(row.Id), new ExpanderProps("Input schema", [Text(more).Mono()], AutomationName: $"{row.Label} input schema"))
                        : null
                ];

            case AppSettingRowKind.Action:
                return Button(row.Label, IconOf(row.Id))
                    .Key($"apps:{appId}:{row.Id}")
                    .Small()
                    .Disabled(!row.Enabled)
                    .Sends(new SettingsAppSettingApply(appId, row.Id))
                    .ToNode();

            case AppSettingRowKind.Danger:
                return DangerButton(row.Label, "unplug")
                    .Key($"apps:{appId}:{row.Id}")
                    .Small()
                    .Disabled(!row.Enabled)
                    .Sends(new SettingsAppSettingApply(appId, row.Id))
                    .ToNode();

            case AppSettingRowKind.Link:
                return HStack(Space.Sm)[
                    Text(row.Label).Muted(),
                    FlexSpacer(),
                    GhostButton(row.Value ?? row.Label, "chevron-right")
                        .Key($"apps:{appId}:{row.Id}")
                        .Small()
                        .WithIntent(IntentKind.OpenWindow, row.Link ?? "")
                ];

            default:
                return InfoRow(row.Label, row.Value ?? "");
        }
    }

    private static Node InfoRow(string label, string value)
        => HStack(Space.Sm)[Text(label).Muted(), FlexSpacer(), Text(value).Tabular()];

    // A tool's detail is its description, then a blank line and its input schema.
    internal static (string? Summary, string? More) SplitDetail(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail)) { return (null, null); }
        var split = detail.IndexOf("\n\n", StringComparison.Ordinal);
        return split < 0 ? (detail, null) : (detail[..split], detail[(split + 2)..]);
    }

    private static string IconOf(string rowId) => rowId switch
    {
        "probe" => "refresh-cw",
        _ => "check",
    };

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
        var kind => kind,
    };
}
