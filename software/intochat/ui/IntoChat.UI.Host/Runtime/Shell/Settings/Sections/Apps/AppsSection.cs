using static IntoChat.UI.Kit;

namespace IntoChat.Apps.Settings.Sections;

internal sealed class AppsSection : ISettingsSection
{
    public IReadOnlyList<string> Pages => ["apps"];

    public Node Render(string pageId, SettingsContext context)
    {
        var subPage = context.App.SubPage;
        if (AppsSettingsDomain.IsBuiltInAppsPage(subPage ?? "")) { return SettingsPageRenderer.Render(AppsMemory.Page(context), context); }
        return SettingsPageRenderer.Render(string.IsNullOrWhiteSpace(subPage) ? ListPage(context) : AppPage(context, subPage!), context);
    }

    private static SettingsPageModel ListPage(SettingsContext context)
    {
        var rows = (context.App.Apps.Apps ?? []).Select(app =>
        {
            var subtitle = string.Join("  ·  ", new[]
            {
                app.Publisher, app.Version, KindOf(app),
                app.CapabilityCount > 0 ? $"{app.CapabilityCount} permission(s)" : null, app.Description,
            }.Where(static v => !string.IsNullOrWhiteSpace(v)));
            return new SettingsRowModel($"apps:page-{app.Id}", app.Title, subtitle,
                Control: _ => HStack(
                    Space.Sm,
                    app.UpdateAvailable ? StatusPill(StatusKind.NeedsYou, "Update available") : null,
                    Kit.Button("Settings", new SettingsNavigate("apps", app.Id), ButtonVariant.Ghost, "chevron-right", $"apps:open-page-{app.Id}", small: true)),
                Icon: string.IsNullOrWhiteSpace(app.Icon) ? "layout-grid" : app.Icon);
        }).ToList();

        return new SettingsPageModel("apps", "Apps", "Every app has a page here: what it is, and what Ino may do with it.",
            [new SettingsGroupModel("installed", "Installed", rows.Count > 0 ? rows : [new SettingsRowModel("none", "No apps are installed yet.")])],
            Trailing: _ => Kit.Button("Install app", new SettingsNavigate("apps", "", "install-link"), ButtonVariant.Primary, "plus", "apps:install-link", small: true));
    }

    private static SettingsPageModel AppPage(SettingsContext context, string appId)
    {
        var state = context.App.Apps;
        var tile = state.Apps?.FirstOrDefault(a => string.Equals(a.Id, appId, StringComparison.OrdinalIgnoreCase));
        var title = tile?.Title ?? appId;
        var groups = (state.Page?.Sections ?? []).Select(s => AppSectionGroup(state, appId, s)).ToList();
        var leading = new List<SettingsCustomField>();
        if (state.Page?.Notice is { Length: > 0 } notice) { leading.Add(new(_ => new InfoBar(title, notice))); }
        if (state.Error is { Length: > 0 } error) { leading.Add(new(_ => new InfoBar("Could not save", error, "error"))); }
        return new SettingsPageModel($"apps-{appId}", title, tile?.Description, groups, BackLabel: "Apps", Back: _ => Sends(new SettingsGoBack()),
            Trailing: _ => Kit.Button("Open app", new Intent(IntentKind.OpenWindow, $"os://window/open?app={Uri.EscapeDataString(appId)}"), ButtonVariant.Soft, "external-link", $"apps:open-{appId}", small: true),
            Leading: leading);
    }

    private static SettingsGroupModel AppSectionGroup(AppsSettingsState state, string appId, AppSettingsSection section)
    {
        var query = section.Searchable ? state.ToolQuery.Trim() : "";
        var rows = new List<SettingsRowModel>();
        if (section.Searchable)
        {
            var count = section.Rows.Count(static r => r.Kind == AppSettingRowKind.Toggle);
            rows.Add(new($"{section.Id}:search", "Find a tool", Below: _ => (Field("Search", FieldKind.Search, $"Search {count} tools…", $"apps:{appId}:search") with { Value = state.ToolQuery }).SendsOnChange(new SettingsAppFilter())));
        }

        var actions = new List<Node>();
        foreach (var row in section.Rows)
        {
            if (row.Kind is AppSettingRowKind.Action or AppSettingRowKind.Danger) { actions.Add(ActionButton(appId, row)); continue; }
            if (query.Length > 0 && row.Kind == AppSettingRowKind.Toggle && !row.Label.Contains(query, StringComparison.OrdinalIgnoreCase) && !(row.Detail?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)) { continue; }
            rows.Add(AppRow(state, appId, row));
        }

        if (actions.Count > 0)
        {
            rows.Add(new($"{section.Id}:actions", section.Rows.Any(static r => r.Kind == AppSettingRowKind.Danger) ? "Manage" : "Actions", Control: _ => HStack(Space.Sm, [.. actions])));
        }

        return new SettingsGroupModel(section.Id, CleanTitle(section.Title), rows, Description: section.Description,
            Trailing: section.Searchable ? _ => new Text(CountOf(section.Title)) { Tone = "muted", Tabular = true } : null);
    }

    private static SettingsRowModel AppRow(AppsSettingsState state, string appId, AppSettingRow row) => row.Kind switch
    {
        AppSettingRowKind.Toggle => BuildToggleRow(state, appId, row),
        AppSettingRowKind.Link => new($"apps:{appId}:{row.Id}", row.Label,
            Control: _ => Kit.Button(row.Value ?? row.Label, new Intent(IntentKind.OpenWindow, row.Link ?? ""), ButtonVariant.Ghost, "chevron-right", $"apps:{appId}:{row.Id}", small: true)),
        _ => new($"apps:{appId}:{row.Id}", row.Label, row.Value),
    };

    private static SettingsRowModel BuildToggleRow(AppsSettingsState state, string appId, AppSettingRow row)
    {
        var (summary, schema) = SplitDetail(row.Detail);
        var open = schema is not null && string.Equals(state.OpenSchema, row.Id, StringComparison.Ordinal);
        var tag = row.Value switch { "reads" => "Reads", "changes" => "Changes", _ => null };
        return new SettingsRowModel($"apps:{appId}:{row.Id}", row.Label, summary,
            Control: ctx => HStack(
                Space.Sm,
                schema is null ? null : Kit.Button(open ? "Hide input" : "Show input", new SettingsAppToggleSchema(row.Id), ButtonVariant.Ghost, "braces", $"apps:{appId}:{row.Id}:schema", small: true),
                ctx.Children.ToggleSwitch(
                    SettingsApp.ToggleKey(row.Id),
                    row.Label,
                    row.On,
                    Sends(new SettingsAppSettingApply(appId, row.Id, row.On)),
                    row.Enabled)),
            Below: open ? _ => new CodeBlockNode(schema!, "json", "Input schema", MaxHeight: 240) : null,
            Tag: tag);
    }

    private static Node ActionButton(string appId, AppSettingRow row)
        => Kit.Button(
            row.Label,
            new SettingsAppSettingApply(appId, row.Id),
            row.Kind == AppSettingRowKind.Danger ? ButtonVariant.DangerSecondary : ButtonVariant.Secondary,
            row.Id == "probe" ? "refresh-cw" : null,
            $"apps:{appId}:{row.Id}",
            small: true) with { Enabled = row.Enabled };

    internal static string CleanTitle(string title) => title.Split(" · ", 2)[0];
    private static string CountOf(string title) => title.Split(" · ", 2) is [_, var count] ? count : "";

    internal static (string? Summary, string? More) SplitDetail(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail)) { return (null, null); }
        var split = detail.IndexOf("\n\n", StringComparison.Ordinal);
        return split < 0 ? (detail, null) : (detail[..split], detail[(split + 2)..].Replace("Input schema: ", "", StringComparison.Ordinal));
    }

    private static string KindOf(AppTile? tile) => tile?.Kind switch { null or "" => "App", "compiled" => "Built in", var k => k };
}
