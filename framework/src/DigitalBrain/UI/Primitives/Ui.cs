namespace DigitalBrain.UI;

public static class Ui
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
        bool paneToggles = true) =>
        new(key, sidebar, body, toolbar, inspector, automationName, transition, edgeToEdge, windowStatus, windowStatusLabel, externalUrl, sidebarResizable, paneToggles);

    public static SettingsPageNode SettingsPage(string key, string title, IReadOnlyList<Node> sections, string? line = null,
        string? backLabel = null, Command? back = null, Node? meta = null, Node? trailing = null, bool danger = false) =>
        new(key, title, sections, line, backLabel, back, meta, trailing, danger);

    public static SettingsSectionNode SettingsSection(string key, string label, IReadOnlyList<Node> children, Node? trailing = null,
        string? description = null, bool flat = false) =>
        new(key, label, children, trailing, description, flat);

    public static SettingRowNode SettingRow(string key, string label, string? help = null, Node? control = null, Node? below = null,
        string? icon = null, string? tag = null) =>
        new(key, label, help, control, below, icon, tag);

    public static ThreadRowNode ThreadRow(string key, string title, string icon, Command? command = null, string? preview = null,
        bool active = false, int unread = 0, bool working = false, bool pinned = false) =>
        new(key, title, icon, command, preview, active, unread, working, pinned);


    public static NavItemNode NavItem(
        string key,
        string label,
        string icon,
        string action,
        bool selected = false,
        string? badge = null,
        Command? command = null,
        string automationName = "",
        string? subtitle = null) =>
        new(key, label, icon, action, selected, badge, command, string.IsNullOrEmpty(automationName) ? label : automationName, subtitle);

    public static StatCardNode StatCard(
        string key,
        string label,
        string value,
        string? delta = null,
        BadgeTone tone = BadgeTone.Neutral,
        string? icon = null,
        string automationName = "") =>
        new(key, label, value, delta, tone, icon, automationName);

    public static WebBrowser WebBrowser(
        string url,
        string? title = null,
        string key = "web-browser",
        double height = 520,
        string executionMode = "wasm-ui",
        string automationName = "",
        string chrome = "full",
        bool embedBlocked = false) =>
        new(key, url, title, height, executionMode, automationName, chrome, embedBlocked);

    public static MetricTileNode MetricTile(
        string id,
        string appId,
        string title,
        string value,
        string? delta = null,
        string deltaTone = "neutral",
        string? statusLabel = null,
        string statusTone = "neutral",
        IReadOnlyList<double>? sparkline = null,
        double? threshold = null,
        IReadOnlyList<Button>? actions = null) =>
        new(id, appId, title, value, delta, deltaTone, statusLabel, statusTone, sparkline, threshold, actions);

    public static DiffCardNode DiffCard(
        string id,
        string repo,
        string targetBranch,
        string headSha,
        int filesChanged,
        int additions,
        int deletions,
        IReadOnlyList<DiffFileNode> files) =>
        new(id, repo, targetBranch, headSha, filesChanged, additions, deletions, files);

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
        string automationName = "") =>
        new(key, appId, title, icon, category, launch, dock, appKind, description, command, automationName);

    public static MasterDetailNode MasterDetail(
        string key,
        string title,
        Node master,
        Node detail,
        string? subtitle = null,
        Node? headerActions = null,
        Node? banner = null,
        double masterWidth = 340,
        string automationName = "") =>
        new(key, title, master, detail, subtitle, headerActions, banner, masterWidth, automationName);

    public static WorkbenchPageNode WorkbenchPage(
        string key,
        string title,
        Node stage,
        string? subtitle = null,
        Node? headerActions = null,
        Node? toolbar = null,
        Node? banner = null,
        bool padStage = true,
        string automationName = "") =>
        new(key, title, stage, subtitle, headerActions, toolbar, banner, padStage, automationName);
}
