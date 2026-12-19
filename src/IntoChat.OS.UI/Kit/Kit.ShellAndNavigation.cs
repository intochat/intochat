using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.UI;

namespace IntoChat.OS.UI;

public static partial class Kit
{
    public static AppShellNode AppShell(
        string key,
        Node? sidebar,
        Node body,
        Node? toolbar = null,
        Node? inspector = null,
        string automationName = "",
        string transition = "",
        bool edgeToEdge = false,
        string windowStatus = "",
        string windowStatusLabel = "",
        string externalUrl = "",
        bool sidebarResizable = true,
        bool paneToggles = true)
        => Ui.AppShell(key, sidebar, body, toolbar, inspector, automationName, transition, edgeToEdge, windowStatus, windowStatusLabel, externalUrl, sidebarResizable, paneToggles);

    [DesignComponent(
        "Layout/MasterDetail",
        flutterSymbol: "UiMasterDetail",
        csharpSnippet: """MasterDetail("catalog", "Marketplace", masterNode, detailNode, subtitle: "Verified skills")""",
        flutterTemplate: """UiMasterDetail(title: "{Title}", subtitle: "{Subtitle}", master: master, detail: detail)""",
        CatalogKind = "masterDetail")]
    public static MasterDetailNode MasterDetail(
        string key,
        string title,
        Node master,
        Node detail,
        string? subtitle = null,
        Node? headerActions = null,
        Node? banner = null,
        double masterWidth = 340,
        string automationName = "")
        => Ui.MasterDetail(key, title, master, detail, subtitle, headerActions, banner, masterWidth, automationName);

    public static WorkbenchPageNode WorkbenchPage(
        string key,
        string title,
        Node stage,
        string? subtitle = null,
        Node? headerActions = null,
        Node? toolbar = null,
        Node? banner = null,
        bool padStage = true,
        string automationName = "")
        => Ui.WorkbenchPage(key, title, stage, subtitle, headerActions, toolbar, banner, padStage, automationName);

    public static Command NavigateToCommand<TArgs>(
        TArgs args,
        string? fromNeuron = null,
        string transition = ViewTransition.FadeThrough,
        string? correlationId = null,
        string target = ".")
    {
        var argsJson = args is null ? null : RuntimeProtocol.SerializeToElement(args, typeof(TArgs)).GetRawText();
        var command = ScreenCommands.Sends(new UiNavigateTo(argsJson, fromNeuron, transition, correlationId));
        return string.IsNullOrWhiteSpace(target) ? command : command with { Target = target };
    }

    public static Command NavigateFromCommand(
        string? toNeuron = null,
        string? route = null,
        bool force = false,
        string target = ".")
    {
        var command = ScreenCommands.Sends(new UiNavigateFrom(toNeuron, route, force));
        return string.IsNullOrWhiteSpace(target) ? command : command with { Target = target };
    }

    [System.Runtime.CompilerServices.OverloadResolutionPriority(1)]
    [DesignComponent(
        "Navigation/ListItem",
        flutterSymbol: "UiListItem",
        csharpSnippet: """NavItem(key, label, icon, action, selected: selected, command: onTap)""",
        flutterTemplate: """UiListItem(title: label, selected: isSelected, icon: icon, trailing: {Trailing}, onTap: dispatch)""",
        CatalogKind = "navItem")]
    public static NavItemNode NavItem(
        string key,
        string label,
        string icon,
        string action,
        bool selected = false,
        string? badge = null,
        Command? command = null,
        string automationName = "",
        string? subtitle = null)
        => Ui.NavItem(key, label, icon, action, selected, badge, command, string.IsNullOrWhiteSpace(automationName) ? label : automationName, subtitle);

    public static SettingsPageNode SettingsPage(string key, string title, IReadOnlyList<Node> sections, string? line = null,
        string? backLabel = null, Command? back = null, Node? meta = null, Node? trailing = null, bool danger = false)
        => Ui.SettingsPage(key, title, sections, line, backLabel, back, meta, trailing, danger);

    public static SettingsSectionNode SettingsSection(string key, string label, IReadOnlyList<Node> children, Node? trailing = null,
        string? description = null, bool flat = false)
        => Ui.SettingsSection(key, label, children, trailing, description, flat);

    public static SettingRowNode SettingRow(string key, string label, string? help = null, Node? control = null, Node? below = null,
        string? icon = null, string? tag = null)
        => Ui.SettingRow(key, label, help, control, below, icon, tag);

    public static ThreadRowNode ThreadRow(string key, string title, string icon, Command? command = null, string? preview = null,
        bool active = false, int unread = 0, bool working = false, bool pinned = false)
        => Ui.ThreadRow(key, title, icon, command, preview, active, unread, working, pinned);

    public static AppTileNode AppTile(
        string key,
        string appId,
        string title,
        string? icon = null,
        string? category = null,
        AppLaunch launch = AppLaunch.Windowed,
        int? dock = null,
        string appKind = "compiled",
        string? description = null,
        Command? command = null,
        string automationName = "")
        => Ui.AppTile(key, appId, title, icon, category, launch, dock, appKind, description, command, automationName);

    public static WebBrowser WebBrowser(
        string url,
        string? title = null,
        string key = "web-browser",
        double height = 520,
        string executionMode = "wasm-ui",
        string automationName = "",
        string chrome = "full",
        bool embedBlocked = false)
        => Ui.WebBrowser(url, title, key, height, executionMode, automationName, chrome, embedBlocked);
}
