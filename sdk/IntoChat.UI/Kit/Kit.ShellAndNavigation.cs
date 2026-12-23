namespace IntoChat.UI;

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
        => new AppShellNode(key, sidebar, body, toolbar, inspector, automationName, transition, edgeToEdge, windowStatus, windowStatusLabel, externalUrl, sidebarResizable, paneToggles);

    [System.Runtime.CompilerServices.OverloadResolutionPriority(1)]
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
        => new NavItemNode(key, label, icon, action, selected, badge, command, string.IsNullOrWhiteSpace(automationName) ? label : automationName, subtitle);

    public static SettingsPageNode SettingsPage(string key, string title, IReadOnlyList<Node> sections, string? line = null,
        string? backLabel = null, Command? back = null, Node? meta = null, Node? trailing = null, bool danger = false)
        => new SettingsPageNode(key, title, sections, line, backLabel, back, meta, trailing, danger);

    public static SettingsSectionNode SettingsSection(string key, string label, IReadOnlyList<Node> children, Node? trailing = null,
        string? description = null, bool flat = false)
        => new SettingsSectionNode(key, label, children, trailing, description, flat);

    public static SettingRowNode SettingRow(string key, string label, string? help = null, Node? control = null, Node? below = null,
        string? icon = null, string? tag = null)
        => new SettingRowNode(key, label, help, control, below, icon, tag);

    public static ThreadRowNode ThreadRow(string key, string title, string icon, Command? command = null, string? preview = null,
        bool active = false, int unread = 0, bool working = false, bool pinned = false)
        => new ThreadRowNode(key, title, icon, command, preview, active, unread, working, pinned);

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
        => new AppTileNode(key, appId, title, icon, category, launch, dock, appKind, description, command, automationName);

    public static WebBrowser WebBrowser(
        string url,
        string? title = null,
        string key = "web-browser",
        double height = 520,
        string executionMode = "wasm-ui",
        string automationName = "",
        string chrome = "full",
        bool embedBlocked = false)
        => new WebBrowser(url, title, key, height, executionMode, automationName, chrome, embedBlocked);
}
