using IntoChat.Software.Settings.Internal.Settings.Rendering;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Host;
using static IntoChat.Sdk.UI.Kit.Kit;

namespace IntoChat.Software.Settings.Internal.Settings.Sections.Apps;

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
            [new SettingsGroupModel("installed", "Installed", rows.Count > 0 ? rows : [new SettingsRowModel("none", "No apps are installed yet.")])])
        {
            Trailing = _ => Kit.Button("Install app", new SettingsNavigate("apps", "", "install-link"), ButtonVariant.Primary, "plus", "apps:install-link", small: true),
        };
    }

    private static SettingsPageModel AppPage(SettingsContext context, string appId)
    {
        var state = context.App.Apps;
        var tile = state.Apps?.FirstOrDefault(a => string.Equals(a.Id, appId, StringComparison.OrdinalIgnoreCase));
        var title = tile?.Title ?? appId;
        var leading = new List<SettingsCustomField>();
        if (state.Error is { Length: > 0 } error) { leading.Add(new(_ => new InfoBar("Could not save", error, "error"))); }
        return new SettingsPageModel($"apps-{appId}", title, tile?.Description, [], BackLabel: "Apps", Back: _ => Sends(new SettingsGoBack()),
            Leading: leading)
        {
            Trailing = _ => Kit.Button("Open app", new Intent(IntentKind.OpenWindow, $"os://window/open?app={Uri.EscapeDataString(appId)}"), ButtonVariant.Soft, "external-link", $"apps:open-{appId}", small: true),
        };
    }

    internal static string CleanTitle(string title) => title.Split(" · ", 2)[0];

    internal static (string? Summary, string? More) SplitDetail(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail)) { return (null, null); }
        var split = detail.IndexOf("\n\n", StringComparison.Ordinal);
        return split < 0 ? (detail, null) : (detail[..split], detail[(split + 2)..].Replace("Input schema: ", "", StringComparison.Ordinal));
    }

    private static string KindOf(AppTile? tile) => tile?.Kind switch { null or "" => "App", "compiled" => "Built in", var k => k };
}
