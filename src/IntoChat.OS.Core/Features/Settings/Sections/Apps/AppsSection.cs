using System.Globalization;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Packages;
using IntoChat.OS.UI;
using Microsoft.Extensions.Logging;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings.Sections;

/// <summary>Installed apps, one page per app, and Ino's memory: everything an app may do with this brain.</summary>
internal sealed class AppsSection : ISettingsSection
{
    public IReadOnlyList<string> Pages => ["apps"];

    public Node Render(string pageId, SettingsContext context)
    {
        var subPage = context.App.SubPage;
        if (AppsSettingsDomain.IsBuiltInAppsPage(subPage ?? ""))
        {
            return SettingsPageRenderer.Render(AppsMemoryPage(context), context);
        }

        return SettingsPageRenderer.Render(
            string.IsNullOrWhiteSpace(subPage) ? ListPage(context) : AppPage(context, subPage!),
            context);
    }

    private static SettingsPageModel ListPage(SettingsContext context)
    {
        var apps = context.App.Apps.Apps ?? [];
        var rows = apps.Select(app =>
        {
            var subtitle = string.Join("  ·  ", new[]
            {
                app.Publisher,
                app.Version,
                KindOf(app),
                app.CapabilityCount > 0 ? $"{app.CapabilityCount} permission(s)" : null,
                app.Description,
            }.Where(static value => !string.IsNullOrWhiteSpace(value)));
            return new SettingsRowModel(
                $"apps:page-{app.Id}",
                app.Title,
                subtitle,
                Control: _ => HStack(Space.Sm)[
                    app.UpdateAvailable ? StatusPill(StatusKind.NeedsYou, "Update available") : null,
                    GhostButton("Settings", "chevron-right")
                        .Key($"apps:open-page-{app.Id}")
                        .Small()
                        .Sends(new SettingsNavigate("apps", app.Id))
                ],
                Icon: string.IsNullOrWhiteSpace(app.Icon) ? "layout-grid" : app.Icon);
        }).ToList();

        return new SettingsPageModel(
            "apps",
            "Apps",
            "Every app has a page here: what it is, and what Ino may do with it.",
            [
                new SettingsGroupModel("installed", "Installed",
                    rows.Count > 0 ? rows : [new SettingsRowModel("none", "No apps are installed yet.")]),
            ],
            Trailing: _ => PrimaryButton("Install app", "plus")
                .Key("apps:install-link")
                .Small()
                .Sends(new SettingsNavigate("apps", "", "install-link")));
    }

    private static SettingsPageModel AppPage(SettingsContext context, string appId)
    {
        var state = context.App.Apps;
        var tile = state.Apps?.FirstOrDefault(a => string.Equals(a.Id, appId, StringComparison.OrdinalIgnoreCase));
        var title = tile?.Title ?? appId;
        var page = state.Page;

        var groups = new List<SettingsGroupModel>();
        foreach (var section in page?.Sections ?? [])
        {
            groups.Add(AppSectionGroup(state, appId, section));
        }

        var leading = new List<SettingsCustomField>();
        if (page?.Notice is { Length: > 0 } notice)
        {
            leading.Add(new SettingsCustomField(_ => Banner(title, notice)));
        }
        if (state.Error is { Length: > 0 } error)
        {
            leading.Add(new SettingsCustomField(_ => Banner("Could not save", error, tone: "error")));
        }

        return new SettingsPageModel(
            $"apps-{appId}",
            title,
            tile?.Description,
            groups,
            BackLabel: "Apps",
            Back: _ => Sends(new SettingsGoBack()),
            Trailing: _ => SoftButton("Open app", "external-link")
                .Key($"apps:open-{appId}")
                .Small()
                .WithIntent(IntentKind.OpenWindow, $"os://window/open?app={Uri.EscapeDataString(appId)}"),
            Leading: leading);
    }

    internal static SettingsGroupModel RenderPackageSchemaGroup(
        AppsSettingsState state,
        string appId,
        PackageSettingSchema schema,
        IReadOnlyDictionary<string, string>? currentValues = null)
    {
        var section = AppSettingsSchemaValidator.BuildSettingsSection(
            sectionId: $"package-schema-{appId}",
            title: "Package settings",
            schema: schema,
            currentValues: currentValues,
            description: "Declarative settings defined by intochat.package.json.");
        return AppSectionGroup(state, appId, section);
    }

    private static SettingsGroupModel AppSectionGroup(AppsSettingsState state, string appId, AppSettingsSection section)
    {
        var query = section.Searchable ? state.ToolQuery.Trim() : "";
        var rows = new List<SettingsRowModel>();
        if (section.Searchable)
        {
            var count = section.Rows.Count(static r => r.Kind == AppSettingRowKind.Toggle);
            // The field takes the row's full width; a label beside it would leave the field no room.
            rows.Add(new SettingsRowModel(
                $"{section.Id}:search",
                "Find a tool",
                Below: _ => SearchField($"Search {count} tools…")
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

            rows.Add(AppRow(state, appId, row));
        }

        if (actions.Count > 0)
        {
            rows.Add(new SettingsRowModel(
                $"{section.Id}:actions",
                section.Rows.Any(static r => r.Kind == AppSettingRowKind.Danger) ? "Manage" : "Actions",
                Control: _ => HStack(Space.Sm, [.. actions])));
        }

        return new SettingsGroupModel(
            section.Id,
            CleanTitle(section.Title),
            rows,
            Description: section.Description,
            Trailing: section.Searchable ? _ => Text(CountOf(section.Title)).Muted().Tabular().ToNode() : null);
    }

    private static SettingsRowModel AppRow(AppsSettingsState state, string appId, AppSettingRow row)
    {
        switch (row.Kind)
        {
            case AppSettingRowKind.Toggle:
                var (summary, schema) = SplitDetail(row.Detail);
                var open = schema is not null && string.Equals(state.OpenSchema, row.Id, StringComparison.Ordinal);
                var tag = row.Value switch { "reads" => "Reads", "changes" => "Changes", _ => null };
                return new SettingsRowModel(
                    $"apps:{appId}:{row.Id}",
                    row.Label,
                    summary,
                    Control: ctx => HStack(Space.Sm)[
                        schema is null
                            ? null
                            : GhostButton(open ? "Hide input" : "Show input", "braces")
                                .Key($"apps:{appId}:{row.Id}:schema")
                                .Small()
                                .Sends(new SettingsAppToggleSchema(row.Id))
                                .ToNode(),
                        ctx.Children.ToggleSwitch(
                            SettingsApp.ToggleKey(row.Id),
                            new ToggleSwitchProps(
                                "",
                                IsEnabled: row.Enabled,
                                AutomationName: row.Label,
                                IsOn: row.On,
                                OnChange: Sends(new SettingsAppSettingApply(appId, row.Id, row.On)),
                                Locked: !row.Enabled,
                                LockedReason: row.Enabled ? null : "Enforced by app manifest policy."))
                    ],
                    Below: open ? _ => CodeFeatureBlock("Input schema", schema!, language: "json", maxHeight: 240) : null,
                    Tag: tag);

            case AppSettingRowKind.Link:
                return new SettingsRowModel(
                    $"apps:{appId}:{row.Id}",
                    row.Label,
                    Control: _ => GhostButton(row.Value ?? row.Label, "chevron-right")
                        .Key($"apps:{appId}:{row.Id}")
                        .Small()
                        .WithIntent(IntentKind.OpenWindow, row.Link ?? ""));

            default:
                return new SettingsRowModel($"apps:{appId}:{row.Id}", row.Label, row.Value);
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

    private static SettingsPageModel AppsMemoryPage(SettingsContext context) => AppsMemory.Page(context);
}
