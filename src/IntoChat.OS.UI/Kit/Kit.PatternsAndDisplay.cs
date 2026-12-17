using DigitalBrain.UI;
using IntoChat.OS.UI.Dispatch;

namespace IntoChat.OS.UI;

public static partial class Kit
{
    // ── Content & Status (DESIGN.md §2.5) ────────────────────────────────────

    /// <summary>Body text (<see cref="DigitalBrain.UI.Text"/>).</summary>
    public static TextBuilder Text(string value)
        => new(value);

    /// <summary>Muted secondary text (<c>tone: "muted"</c>).</summary>
    public static TextBuilder MutedText(string value)
        => new(value, "muted");

    /// <summary>Markdown text (<see cref="DigitalBrain.UI.Markdown"/>): headings, lists, emphasis, links and code drawn by the client.</summary>
    public static Markdown Markdown(string value) => new(value ?? string.Empty);

    /// <summary>Display heading (<see cref="DigitalBrain.UI.Heading"/>).</summary>
    public static Heading Heading(string value, int level = 2, string? subtitle = null)
        => new(value, level, subtitle);

    /// <summary>
    /// Accessible semantic status pill (<c>DESIGN.md</c> §2.5: "Status Is Never Colour Alone")
    /// pairing every <see cref="StatusKind"/> with its canonical tone and Lucide icon prefix.
    /// </summary>
    public static TagPill StatusPill(StatusKind status, string label)
    {
        ArgumentNullException.ThrowIfNull(label);
        var (tone, icon) = StatusLook(status);
        return new TagPill(label, tone, icon);
    }

    private static (string Tone, string? Icon) StatusLook(StatusKind status) => status switch
    {
        StatusKind.Done => ("done", Icons.Check),
        StatusKind.Working => ("working", Icons.LoaderCircle),
        StatusKind.Error => ("error", Icons.TriangleAlert),
        StatusKind.NeedsYou => ("accent", Icons.Hand),
        _ => ("neutral", null),
    };

    /// <summary>Alias for <see cref="StatusPill(StatusKind, string)"/> aligned with the UI Kit component catalogue.</summary>
    [DesignComponent(
        "Display/StatusChip",
        flutterSymbol: "UiStatusChip",
        csharpSnippet: """StatusChip(StatusKind.{Status}, label)""",
        flutterTemplate: """UiStatusChip(status: IcStatusKind.{Status}, label: label)""",
        CatalogKind = "tagPill")]
    public static TagPill StatusChip(StatusKind status, string label)
        => StatusPill(status, label);

    /// <summary>Tactile (26px) or flat (20px) keyboard shortcut keycap (<c>FigCraft</c> <c>Display/KeyCap</c>, <c>DESIGN.md</c> §11.10).</summary>
    [DesignComponent(
        "Display/KeyCap",
        flutterSymbol: "UiKeyCap",
        csharpSnippet: """KeyCap("⌘K", flat: {Style == 'Flat'})""",
        flutterTemplate: """UiKeyCap(keys: "⌘K", flat: isFlat)""",
        CatalogKind = "keyCap")]
    public static KeyCap KeyCap(string keys, bool flat = false)
        => new(keys ?? string.Empty, flat);

    /// <summary>Tabular-numeral (<c>tnum</c>) KPI stat card (<see cref="StatCardNode"/>).</summary>
    public static StatCardNode Metric(
        string label,
        string value,
        string? delta = null,
        BadgeTone tone = BadgeTone.Neutral,
        string? icon = null,
        string? key = null,
        string automationName = "")
        => new(key ?? ButtonBuilder.SlugifyKey("metric", label), label, value, delta, tone, icon, automationName);

    /// <summary>Creates a tabular-numeral (<c>tnum</c>) KPI stat card (forwards to <see cref="DigitalBrain.UI.Ui.StatCard"/>).</summary>
    public static StatCardNode StatCard(
        string key,
        string label,
        string value,
        string? delta = null,
        BadgeTone tone = BadgeTone.Neutral,
        string? icon = null,
        string automationName = "")
        => Ui.StatCard(key, label, value, delta, tone, icon, automationName);

    /// <summary>Creates a studio-grade desktop app shell layout (forwards to <see cref="DigitalBrain.UI.Ui.AppShell"/>).</summary>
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

    /// <summary>Creates a canonical WinUI 3 <c>ListDetailsView</c> master-detail window template.</summary>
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

    /// <summary>Creates a canonical studio/IDE workbench page with deterministic <c>Expanded</c> stage geometry.</summary>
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

    /// <summary>Builds the <see cref="Command"/> that sends typed <see cref="UiNavigateTo"/> arrival arguments to <paramref name="target"/>.</summary>
    public static Command NavigateToCommand<TArgs>(
        TArgs args,
        string? fromNeuron = null,
        string transition = ViewTransition.FadeThrough,
        string? correlationId = null,
        string target = ".")
    {
        var argsJson = args is null
            ? null
            : DigitalBrain.Invocation.RuntimeProtocol.SerializeToElement(args, typeof(TArgs)).GetRawText();
        var command = DigitalBrain.ScreenCommands.Sends(new UiNavigateTo(argsJson, fromNeuron, transition, correlationId));
        return string.IsNullOrWhiteSpace(target) ? command : command with { Target = target };
    }

    /// <summary>Builds the <see cref="Command"/> that sends a <see cref="UiNavigateFrom"/> departure check to <paramref name="target"/>.</summary>
    public static Command NavigateFromCommand(
        string? toNeuron = null,
        string? route = null,
        bool force = false,
        string target = ".")
    {
        var command = DigitalBrain.ScreenCommands.Sends(new UiNavigateFrom(toNeuron, route, force));
        return string.IsNullOrWhiteSpace(target) ? command : command with { Target = target };
    }

    /// <summary>Creates a sidebar navigation item (forwards to <see cref="DigitalBrain.UI.Ui.NavItem"/>).</summary>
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

    /// <summary>A settings or app page: the page anatomy every Settings and app page uses.</summary>
    [DesignComponent(
        "Surface/SheetFrame",
        flutterSymbol: "UiSheet",
        csharpSnippet: """SettingsPage(key, title, sections)""",
        flutterTemplate: """UiSheet(title: title, child: {Body}, footer: {Footer})""",
        CatalogKind = "settingsPage")]
    public static SettingsPageNode SettingsPage(string key, string title, IReadOnlyList<Node> sections, string? line = null,
        string? backLabel = null, Command? back = null, Node? meta = null, Node? trailing = null, bool danger = false)
        => Ui.SettingsPage(key, title, sections, line, backLabel, back, meta, trailing, danger);

    /// <summary>A group label over a hairline panel of rows.</summary>
    public static SettingsSectionNode SettingsSection(string key, string label, IReadOnlyList<Node> children, Node? trailing = null,
        string? description = null, bool flat = false)
        => Ui.SettingsSection(key, label, children, trailing, description, flat);

    /// <summary>One setting: label and help at the left, the control at the right.</summary>
    public static SettingRowNode SettingRow(string key, string label, string? help = null, Node? control = null, Node? below = null,
        string? icon = null, string? tag = null)
        => Ui.SettingRow(key, label, help, control, below, icon, tag);

    /// <summary>One thread in a chat sidebar.</summary>
    public static ThreadRowNode ThreadRow(string key, string title, string icon, Command? command = null, string? preview = null,
        bool active = false, int unread = 0, bool working = false, bool pinned = false)
        => Ui.ThreadRow(key, title, icon, command, preview, active, unread, working, pinned);

    /// <summary>A status as an icon and a word (a <see cref="Badge"/> drawn as a word), never a coloured dot; the tone picks the icon.</summary>
    public static Badge StatusWord(StatusKind kind, string label) => new(label, StatusLook(kind).Tone) { Word = true };

    /// <summary>The command that brings <paramref name="signal"/> to the <c>[On]</c> reaction of the view's own neuron ("."), for a node that takes a <see cref="Command"/>.</summary>
    public static Command Sends<TSignal>(TSignal signal) where TSignal : DigitalBrain.Signal => DigitalBrain.ScreenCommands.Sends(signal);

    /// <summary>Creates an installed-app launcher tile (forwards to <see cref="DigitalBrain.UI.Ui.AppTile"/>).</summary>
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

    /// <summary>Creates a declarative WASM / Web studio browser surface (forwards to <see cref="DigitalBrain.UI.Ui.WebBrowser"/>).</summary>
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

    /// <summary>Honest empty-state prompt (<see cref="EmptyStateNode"/>) with optional suggestion buttons.</summary>
    public static EmptyStateNode Empty(string title, string? body = null, params Button[] suggestions)
        => new(title, body, suggestions.Length == 0 ? null : suggestions);

    /// <summary>Inline status or warning banner (<see cref="InfoBar"/>); a closable one names its <paramref name="key"/> and <paramref name="close"/> command.</summary>
    [DesignComponent(
        "Feedback/InfoBar",
        flutterSymbol: "UiMixInfoBar",
        csharpSnippet: """Banner(title, message, tone: "{Severity}")""",
        flutterTemplate: """UiMixInfoBar(severity: "{Severity}", title: title, body: message, trailing: {Trailing})""",
        CatalogKind = "infoBar")]
    public static InfoBar Banner(string title, string message, string tone = "neutral", Button? action = null, Command? close = null, string key = "")
        => new(title, message, tone, action, close, key);

    /// <summary>Recoverable error boundary card (<see cref="ErrorBoundaryNode"/>) with plain-English message, optional diagnostic details, and optional retry action.</summary>
    [DesignComponent(
        "Feedback/ErrorBoundaryCard",
        flutterSymbol: "UiErrorBoundaryCard",
        csharpSnippet: """ErrorBoundaryCard("Could not load", "The component did not respond.", detail: details, retryLabel: "Retry", retryCommand: Sends(new RetryLoad()))""",
        flutterTemplate: """UiErrorBoundaryCard(title: "{Title}", message: "{Message}", detail: detail, retryLabel: "{RetryLabel}", onRetry: onRetry)""",
        CatalogKind = "errorBoundary")]
    public static ErrorBoundaryNode ErrorBoundaryCard(
        string title,
        string message,
        string? detail = null,
        string retryLabel = "Retry",
        Command? retryCommand = null,
        string retryKey = "retry",
        string automationName = "")
    {
        var label = string.IsNullOrWhiteSpace(retryLabel) ? "Retry" : retryLabel;
        var retry = retryCommand is null
            ? null
            : new DigitalBrain.UI.Button(
                string.IsNullOrWhiteSpace(retryKey) ? "retry" : retryKey,
                label,
                retryCommand,
                AutomationName: label);
        return new ErrorBoundaryNode(title ?? string.Empty, message ?? string.Empty, detail, retry, automationName);
    }

    /// <summary>Recoverable error boundary card (<see cref="ErrorBoundaryNode"/>) accepting an explicit <see cref="DigitalBrain.UI.Button"/> retry control.</summary>
    public static ErrorBoundaryNode ErrorBoundaryCard(
        string title,
        string message,
        string? detail,
        DigitalBrain.UI.Button? retry,
        string automationName = "")
        => new(title ?? string.Empty, message ?? string.Empty, detail, retry, automationName);

    /// <summary>Certification and skill-mastery badge (<see cref="MasteryBadgeNode"/>) showing pass@1, ECE, BDD counts, and mastery/inhibition state.</summary>
    [DesignComponent(
        "Display/MasteryBadge",
        flutterSymbol: "UiMasteryBadge",
        csharpSnippet: """MasteryBadge("Mastered", passRate: 0.96, ece: 0.03, state: "mastered", bddPassed: 12, bddTotal: 12)""",
        flutterTemplate: """UiMasteryBadge(label: "{Label}", passRate: {PassRate}, ece: {Ece}, state: "{State}", bddPassed: {BddPassed}, bddTotal: {BddTotal})""",
        CatalogKind = "masteryBadge")]
    public static MasteryBadgeNode MasteryBadge(
        string label,
        double passRate = 0,
        double ece = 0,
        string state = "pending",
        int bddPassed = 0,
        int bddTotal = 0,
        string automationName = "")
        => new(label ?? string.Empty, passRate, ece, state ?? "pending", bddPassed, bddTotal, automationName);

    /// <summary>Composite secret vault custody prompt pairing PIN-vault lock status, masked secret slot, and seal/unlock actions.</summary>
    [DesignComponent(
        "Security/VaultCustodyPrompt",
        flutterSymbol: "UiVaultCustodyPrompt",
        csharpSnippet: """VaultCustodyPrompt("Seal API key", "Encrypted in your personal PIN vault.", secretName: "OPENAI_API_KEY", isUnlocked: false, sealCommand: Sends(new SealKey()))""",
        flutterTemplate: """UiVaultCustodyPrompt(title: "{Title}", description: "{Description}", secretName: "{SecretName}", isUnlocked: isUnlocked, onSeal: onSeal, onClaimPin: onClaimPin)""")]
    public static Node VaultCustodyPrompt(
        string title,
        string description,
        string? secretName = null,
        bool isUnlocked = false,
        Command? sealCommand = null,
        string sealLabel = "Seal in vault",
        string? claimPinUri = "os://window/secure",
        string keyPrefix = "vault-custody")
    {
        var prefix = string.IsNullOrWhiteSpace(keyPrefix) ? "vault-custody" : keyPrefix.Trim();
        var status = StatusPill(
            isUnlocked ? StatusKind.Done : StatusKind.NeedsYou,
            isUnlocked ? "PIN vault unlocked" : "PIN vault sealed");

        var bodyNodes = new List<Node>();
        if (!string.IsNullOrWhiteSpace(secretName))
        {
            bodyNodes.Add(
                HStack(Space.Sm)[
                    new Badge(secretName, "neutral", Icons.KeyRound),
                    MutedText("secret://••••••••")
                ].ToNode());
        }

        var actionButtons = new List<Node>();
        if (sealCommand is not null)
        {
            actionButtons.Add(
                PrimaryButton(string.IsNullOrWhiteSpace(sealLabel) ? "Seal in vault" : sealLabel, Icons.KeyRound)
                    .Key($"{prefix}-seal")
                    .Small()
                    .Sends(sealCommand)
                    .ToNode());
        }

        if (!isUnlocked && !string.IsNullOrWhiteSpace(claimPinUri))
        {
            actionButtons.Add(
                SoftButton("Unlock PIN vault", Icons.KeyRound)
                    .Key($"{prefix}-unlock")
                    .Small()
                    .WithIntent(IntentKind.OpenWindow, claimPinUri)
                    .ToNode());
        }

        Node? footer = actionButtons.Count > 0
            ? OverflowSafeActionRow(actionButtons, maxVisible: 2, automationName: title ?? "Vault custody actions")
            : null;

        return new Card(
            title ?? "Vault custody",
            description ?? string.Empty,
            bodyNodes,
            Header: status,
            Footer: footer)
        {
            Style = OsMixStyles.Card().Build(),
        };
    }

}
