using DigitalBrain.UI;

namespace IntoChat.OS.UI;

public static partial class Kit
{
    public static TextBuilder Text(string value) => new(value);

    public static TextBuilder MutedText(string value) => new(value, "muted");

    public static Markdown Markdown(string value) => new(value ?? string.Empty);

    public static Heading Heading(string value, int level = 2, string? subtitle = null)
        => new(value, level, subtitle);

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

    [DesignComponent(
        "Display/StatusChip",
        flutterSymbol: "UiStatusChip",
        csharpSnippet: """StatusChip(StatusKind.{Status}, label)""",
        flutterTemplate: """UiStatusChip(status: IcStatusKind.{Status}, label: label)""",
        CatalogKind = "tagPill")]
    public static TagPill StatusChip(StatusKind status, string label)
        => StatusPill(status, label);

    [DesignComponent(
        "Display/KeyCap",
        flutterSymbol: "UiKeyCap",
        csharpSnippet: """KeyCap("⌘K", flat: {Style == 'Flat'})""",
        flutterTemplate: """UiKeyCap(keys: "⌘K", flat: isFlat)""",
        CatalogKind = "keyCap")]
    public static KeyCap KeyCap(string keys, bool flat = false)
        => new(keys ?? string.Empty, flat);

    public static StatCardNode Metric(
        string label,
        string value,
        string? delta = null,
        BadgeTone tone = BadgeTone.Neutral,
        string? icon = null,
        string? key = null,
        string automationName = "")
        => new(key ?? ButtonBuilder.SlugifyKey("metric", label), label, value, delta, tone, icon, automationName);

    public static StatCardNode StatCard(
        string key,
        string label,
        string value,
        string? delta = null,
        BadgeTone tone = BadgeTone.Neutral,
        string? icon = null,
        string automationName = "")
        => Ui.StatCard(key, label, value, delta, tone, icon, automationName);

    public static Badge StatusWord(StatusKind kind, string label)
        => new(label, StatusLook(kind).Tone) { Word = true };

    public static Command Sends<TSignal>(TSignal signal) where TSignal : DigitalBrain.Signal
        => DigitalBrain.ScreenCommands.Sends(signal);

    public static EmptyStateNode Empty(string title, string? body = null, params Button[] suggestions)
        => new(title, body, suggestions.Length == 0 ? null : suggestions);

    [DesignComponent(
        "Feedback/InfoBar",
        flutterSymbol: "UiMixInfoBar",
        csharpSnippet: """Banner(title, message, tone: "{Severity}")""",
        flutterTemplate: """UiMixInfoBar(severity: "{Severity}", title: title, body: message, trailing: {Trailing})""",
        CatalogKind = "infoBar")]
    public static InfoBar Banner(string title, string message, string tone = "neutral", Button? action = null, Command? close = null, string key = "")
        => new(title, message, tone, action, close, key);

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
            : new Button(string.IsNullOrWhiteSpace(retryKey) ? "retry" : retryKey, label, retryCommand, AutomationName: label);
        return new ErrorBoundaryNode(title ?? string.Empty, message ?? string.Empty, detail, retry, automationName);
    }

    public static ErrorBoundaryNode ErrorBoundaryCard(
        string title,
        string message,
        string? detail,
        Button? retry,
        string automationName = "")
        => new(title ?? string.Empty, message ?? string.Empty, detail, retry, automationName);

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
        var status = StatusPill(isUnlocked ? StatusKind.Done : StatusKind.NeedsYou, isUnlocked ? "PIN vault unlocked" : "PIN vault sealed");
        List<Node> bodyNodes = string.IsNullOrWhiteSpace(secretName)
            ? []
            : [HStack(Space.Sm)[new Badge(secretName, "neutral", Icons.KeyRound), MutedText("secret://••••••••")].ToNode()];
        var actions = BuildVaultActions(prefix, isUnlocked, sealCommand, sealLabel, claimPinUri);
        var footer = actions.Count > 0 ? OverflowSafeActionRow(actions, maxVisible: 2, automationName: title ?? "Vault custody actions") : null;
        return new Card(title ?? "Vault custody", description ?? string.Empty, bodyNodes, Header: status, Footer: footer)
        {
            Style = OsMixStyles.Card().Build(),
        };
    }

    private static List<Node> BuildVaultActions(string prefix, bool isUnlocked, Command? sealCommand, string sealLabel, string? claimPinUri)
    {
        var actions = new List<Node>();
        if (sealCommand is not null)
        {
            actions.Add(PrimaryButton(string.IsNullOrWhiteSpace(sealLabel) ? "Seal in vault" : sealLabel, Icons.KeyRound)
                .Key($"{prefix}-seal").Small().Sends(sealCommand).ToNode());
        }
        if (!isUnlocked && !string.IsNullOrWhiteSpace(claimPinUri))
        {
            actions.Add(SoftButton("Unlock PIN vault", Icons.KeyRound)
                .Key($"{prefix}-unlock").Small().WithIntent(IntentKind.OpenWindow, claimPinUri).ToNode());
        }
        return actions;
    }
}
