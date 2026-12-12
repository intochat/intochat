using System.Globalization;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Modules.Apps;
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
                    Below: open ? _ => Text(schema!).Mono().ToNode() : null,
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
    AppTile[]? Apps = null,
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
    [IgnoreExplore]
    public AppsSettingsState ToggleOpenSchema(string? rowId) => this with
    {
        OpenSchema = string.Equals(OpenSchema, rowId, StringComparison.Ordinal) ? null : rowId,
    };

    [IgnoreExplore]
    public AppsSettingsState SetMemoryScope(string? scope) => this with
    {
        MemoryScope = string.IsNullOrWhiteSpace(scope) ? "all" : scope.Trim(),
        MemoryEditingId = null,
        MemoryNotice = null,
        Error = null,
    };

    [IgnoreExplore]
    public AppsSettingsState ToggleMemoryEdit(string? itemId)
    {
        var id = string.IsNullOrWhiteSpace(itemId) ? null : itemId.Trim();
        return this with
        {
            MemoryEditingId = string.Equals(MemoryEditingId, id, StringComparison.Ordinal) ? null : id,
            Error = null,
        };
    }

    [IgnoreExplore]
    public string AppTitleOf(string app)
        => Apps?.FirstOrDefault(a => string.Equals(a.Id, app, StringComparison.OrdinalIgnoreCase))?.Title ?? app;
}

public sealed class AppsSettingsDomain
{
    internal static bool IsBuiltInAppsPage(string subPage) => string.Equals(subPage, "memory", StringComparison.OrdinalIgnoreCase);

    public async Task<SettingsAppState> HydrateAsync(
        SettingsTurn turn, SettingsAppState basis, string? currentSubPage, string? subPage)
    {
        var nextApps = basis.Apps with { Apps = await TryListAppsAsync(turn, basis.Apps), Error = null };
        if (string.IsNullOrWhiteSpace(subPage))
        {
            nextApps = nextApps with { Page = null, ToolQuery = "" };
        }
        else if (IsBuiltInAppsPage(subPage))
        {
            nextApps = await AppsMemoryDomain.LoadMemoryAsync(turn, nextApps with { Page = null, ToolQuery = "", MemoryEditingId = null });
        }
        else
        {
            if (!string.Equals(subPage, currentSubPage, StringComparison.Ordinal)) { nextApps = nextApps with { ToolQuery = "" }; }
            nextApps = nextApps with { Page = await TryReadAppPageAsync(turn, subPage) };
        }

        return basis with { Apps = nextApps };
    }

    public Task<SettingsAppState> MemorySearchAsync(SettingsTurn turn, SettingsAppState state, string? query)
        => AppsMemoryDomain.MemorySearchAsync(turn, state, query);

    public Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemorySaveRuleAsync(
        SettingsTurn turn, SettingsAppState state, SettingsMemorySaveRule req)
        => AppsMemoryDomain.MemorySaveRuleAsync(turn, state, req);

    public Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemorySaveFactAsync(
        SettingsTurn turn, SettingsAppState state, SettingsMemorySaveFact req)
        => AppsMemoryDomain.MemorySaveFactAsync(turn, state, req);

    public Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemoryDeleteAsync(
        SettingsTurn turn, SettingsAppState state, SettingsMemoryDelete req)
        => AppsMemoryDomain.MemoryDeleteAsync(turn, state, req);

    public Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemoryUndoDeleteAsync(SettingsTurn turn, SettingsAppState state)
        => AppsMemoryDomain.MemoryUndoDeleteAsync(turn, state);

    public Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemoryExportAsync(SettingsTurn turn, SettingsAppState state)
        => AppsMemoryDomain.MemoryExportAsync(turn, state);

    public Task<(SettingsAppState Next, SettingsActionResult Outcome)> MemoryBulkClearAsync(
        SettingsTurn turn, SettingsAppState state, SettingsMemoryBulkClear req)
        => AppsMemoryDomain.MemoryBulkClearAsync(turn, state, req);

    public Task<(SettingsAppState Next, SettingsActionResult Outcome)?> HandleMemorySubmittedAsync(
        SettingsTurn turn, SettingsAppState state, string form, Func<string, string> val, Func<string, int, int> intVal)
        => AppsMemoryDomain.HandleMemorySubmittedAsync(turn, state, form, val, intVal);

    public async Task<SettingsAppState?> ApplyAppSettingAsync(
        SettingsTurn turn, SettingsAppState state, string app, AppSettingChange change)
    {
        if (string.IsNullOrWhiteSpace(app) || turn.BrainId is not { } brain) { return null; }
        try
        {
            var page = await turn.Brain.Get<IAppSettings>(IAppSettings.NeuronIdOf(brain, app)).Apply(change);
            var nextApps = state.Apps with { Page = page, Error = null };
            return state with { Apps = nextApps, Status = page.Notice ?? $"Saved {nextApps.AppTitleOf(app)} settings." };
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            turn.Log.LogWarning(error, "Applying {Row} on {App}'s settings failed.", change.RowId, app);
            return state with { Apps = state.Apps with { Error = error.Message }, Status = error.Message };
        }
    }

    private static async Task<AppSettingsPage?> TryReadAppPageAsync(SettingsTurn turn, string app)
    {
        if (turn.BrainId is not { } brain) { return null; }
        try { return await turn.Brain.Get<IAppSettings>(IAppSettings.NeuronIdOf(brain, app)).Read(); }
        catch (Exception error) when (error is not OperationCanceledException) { turn.Log.LogDebug(error, "{App} has no settings of its own.", app); return null; }
    }

    private static async Task<AppTile[]> TryListAppsAsync(SettingsTurn turn, AppsSettingsState current)
    {
        try
        {
            if (turn.OptionalNeuron<IInstalledApps>(IInstalledApps.DefaultKey) is not { } installed) { return current.Apps ?? []; }
            var tiles = await installed.List();
            return [.. tiles.Where(static t => !ShippedApps.Services.Contains(t.Id)).OrderBy(static t => t.Title, StringComparer.OrdinalIgnoreCase)];
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "Installed apps optional."); return current.Apps ?? []; }
    }
}
