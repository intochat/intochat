using System.Globalization;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Apps.Settings.Model;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings.Sections;

internal sealed class AiSection : ISettingsSection
{
    internal const string UsageDetailsUri = "os://window/open?app=usage";
    private static readonly string[] Tabs = ["models", "providers", "voice", "web-tools"];

    public IReadOnlyList<string> Pages => ["models", "keys", "billing"];

    public Node Render(string pageId, SettingsContext context) => pageId switch
    {
        "keys" => SettingsPageRenderer.Render(AiProvidersSubpage.KeysPage(context), context),
        "billing" => SettingsPageRenderer.Render(BillingPage(context), context),
        _ => RenderModelsPage(context),
    };

    private static Node RenderModelsPage(SettingsContext context)
    {
        var subPage = context.App.SubPage?.Trim().ToLowerInvariant();
        if (subPage == "roles") { return SettingsPageRenderer.Render(RolesPage(context), context); }
        if (subPage == "local-server") { return SettingsPageRenderer.Render(AiLocalRuntimeSubpage.LocalServerPage(context), context); }

        var state = context.App.Models;
        return SettingsPageRenderer.Render(
            SelectedTab(subPage) switch
            {
                "providers" => ModelsShell(AiProvidersSubpage.ProvidersGroups(state), subPage),
                "voice" => ModelsShell([AiLocalRuntimeSubpage.VoiceRolesAndPersonaGroup(context)], subPage),
                "web-tools" => ModelsShell([AiProvidersSubpage.WebSearchGroup(state), AiProvidersSubpage.SearchKeysGroup(state)], subPage),
                _ => ModelsShell([PresetGroup(context), ModelsGroup(context), MemoryAndMediaRolesGroup(context)], subPage),
            },
            context);
    }

    private static SettingsPageModel ModelsShell(IReadOnlyList<SettingsGroupModel> groups, string? subPage)
        => new("models", "AI models", "Models, voice and tools.", groups, Leading: [new SettingsCustomField(_ => TabStrip(SelectedTab(subPage)))]);

    private static string SelectedTab(string? subPage)
        => !string.IsNullOrWhiteSpace(subPage) && Tabs.Contains(subPage.Trim().ToLowerInvariant(), StringComparer.Ordinal) ? subPage.Trim().ToLowerInvariant() : "models";

    private static Node TabStrip(string selectedTab) => HStack(Space.Sm)[
        AiTab("models", "Model roles", selectedTab),
        AiTab("providers", "Compute & providers", selectedTab),
        AiTab("voice", "Voice & calls", selectedTab),
        AiTab("web-tools", "Web & tools", selectedTab)
    ];

    private static Node AiTab(string id, string label, string selectedTab) => (selectedTab == id ? PrimaryButton(label) : Button(label))
        .Key($"models:tab:{id}").Small().Style(OsMixStyles.FilterPill(selectedTab == id)).Sends(new SettingsNavigate("models", id)).ToNode();

    private static SettingsGroupModel PresetGroup(SettingsContext context) => SettingsFields.Group("preset", "Preset", context, [
        new ChoiceField("models:preset", "Start from a preset", "Applies one coordinated set of models.", SettingsControls.AiStackPreset,
            SettingsControls.ResolveAiStackPreset(context.App.Models),
            [
                new ComboBoxOption(SettingsControls.PresetChineseCost, ModelPreset.ChineseHybridDefault.DisplayName),
                new ComboBoxOption(SettingsControls.PresetDevDual, ModelPreset.DevDual.DisplayName),
                new ComboBoxOption(SettingsControls.PresetOpenAiCost, ModelPreset.OpenAiCost.DisplayName),
                new ComboBoxOption(SettingsControls.PresetCustom, "Custom"),
            ],
            Managed: SettingsRules.IsManaged(context.App.Models.Variables, SettingsControls.AiStackPreset)),
    ]);

    private static SettingsGroupModel ModelsGroup(SettingsContext context) => SettingsFields.Group("ai-main", "Models", context, [
        RoleField(context, ModelRole.Chat, "Conversation", "The model you talk to."),
        RoleField(context, ModelRole.Think, "Hard thinking", "Planning, engineering and long tasks."),
        RoleField(context, ModelRole.Fast, "Quick tasks", "Titles, routing and classification."),
        new ChoiceField("models:reasoning", "Reasoning effort", "How hard reasoning models think.", SettingsControls.ReasoningEffort,
            SettingsControls.ResolveReasoningEffort(context.App.Models),
            [new("default", "Default"), new("none", "None"), new("low", "Low"), new("medium", "Medium"), new("high", "High")],
            Managed: SettingsRules.IsManaged(context.App.Models.Variables, SettingsControls.ReasoningEffort)),
    ], description: "Only ready models from connected providers, local runtimes, and DGX/OpenAI servers appear in dropdowns.");

    private static SettingsGroupModel MemoryAndMediaRolesGroup(SettingsContext context) => SettingsFields.Group("ai-memory-media", "Memory & media roles", context, [
        RoleField(context, ModelRole.Embed, "Memory embeddings", "Vector indexing and semantic recall across chats, calls, and files."),
        RoleField(context, ModelRole.Image, "Image generation", "Generates images on demand."),
    ]);

    private static SettingsPageModel RolesPage(SettingsContext context) => new("models", "Model roles", "Every job Ino can send to a model.", [
        SettingsFields.Group("roles:language", "Language", context, [
            RoleField(context, ModelRole.Hear, "Captioning (speech to text)", "Transcribes every person in a call."),
            RoleField(context, ModelRole.Speak, "Ino's speech (text to speech)", "How Ino sounds when speaking."),
            RoleField(context, ModelRole.Talk, "Realtime voice", "Voice-to-voice conversation."),
        ]),
        SettingsFields.Group("roles:other", "Memory and images", context, [
            RoleField(context, ModelRole.Embed, "Memory recall", "Finds related memory."),
            RoleField(context, ModelRole.Image, "Images", "Generates images."),
        ]),
    ], BackLabel: "Back to AI models", Back: _ => Sends(new SettingsGoBack()));

    internal static ChoiceField RoleField(SettingsContext context, ModelRole role, string label, string help)
    {
        var state = context.App.Models;
        var rolesByKey = (state.Roles ?? []).ToDictionary(static row => row.Role);
        var row = rolesByKey.TryGetValue(role, out var existing) ? existing : SettingsProviderProjection.DefaultRoleRow(role, state);
        var selected = row.Selected ?? (role == ModelRole.Chat ? state.DefaultModel : null);
        var ready = row.Choices.Where(c => c.Available || string.Equals(c.Id, selected, StringComparison.OrdinalIgnoreCase)).ToArray();
        var options = (ready.Length > 0 ? ready : row.Choices)
            .Select(static c => new ComboBoxOption(c.Id, !c.Available && !string.IsNullOrWhiteSpace(c.Reason) ? $"{c.Label} · {c.Reason}" : c.Label)).ToArray();
        var key = SettingsControls.RoleKey(role);
        return new ChoiceField($"models:role:{role}", label, help, key, selected, options, Managed: SettingsRules.IsManaged(state.Variables, key));
    }

    private static SettingsPageModel BillingPage(SettingsContext context)
    {
        var state = context.App.Models;
        var capped = state.MonthlyBudgetMicros > 0;
        var ratio = capped && state.MonthlyBudgetMicros > 0 ? Math.Clamp(ParseUsd(state.ComputeSpendUsd) / (state.MonthlyBudgetMicros / 1_000_000d), 0d, 1d) : 0d;
        var cloud = CloudSubscriptionSyncView.FromState(state);
        var summary = BillingSummaryField(state, capped, ratio);

        return new SettingsPageModel("billing", "Billing", "Credits, cloud entitlement, and the monthly spend limit.", [
            new SettingsGroupModel("cloud-entitlement", "IntoChat Cloud Entitlement", [
                new("bill-cloud-tier", "Subscription tier", cloud.TierLabel, Control: _ => Text(cloud.StatusLabel).Tabular()),
                new("bill-cloud-quota", "Cloud usage ledger", cloud.QuotaSummary, Control: _ => HStack(Space.Sm)[
                    Text(cloud.UsagePercentLabel).Tabular(),
                    SoftButton("Sync ledger", "refresh-cw").Key("billing-cloud-sync").Small().Sends(new SettingsOpen("billing")).ToNode()
                ]),
            ]),
            new SettingsGroupModel("spending", "Spending", [
                new("bill-credits", "Spent this month", state.ComputeRowsSummary, Control: _ => Text(state.ComputeSpendUsd).Tabular()),
                new("bill-limit", "Monthly spend limit", state.ComputeBudgetExceeded ? "Cap reached" : "Within the cap", Control: _ => Text(state.ComputeBudgetUsd).Tabular()),
                new("billing:caps", "Change the cap", "Cloud model requests stop at this amount each month.", Below: _ => OverflowSafeActionRow([
                    CapButton(state, 10_000_000L, "$10"), CapButton(state, 50_000_000L, "$50"), CapButton(state, 200_000_000L, "$200"),
                    Button("Inherit deployment cap", "gauge").Key("billing-cap-inherit").Small().Style(OsMixStyles.FilterPill(state.MonthlyBudgetMicros <= 0)).Guard(SettingsRules.ValidateBudget(0)).Sends(new SettingsSetBudget(0)).ToNode(),
                    SoftButton("Usage details", "wallet").Key("billing-open-usage").Small().WithIntent(IntentKind.OpenWindow, UsageDetailsUri).ToNode(),
                ], maxVisible: 4, automationName: "Monthly budget cap presets")),
            ]),
        ], Leading: [summary]);
    }

    private static SettingsCustomField BillingSummaryField(ModelsBillingSettingsState state, bool capped, double ratio) => new(_ => VStack(Space.Sm)[
        Grid(3, Space.Sm)[
            MetricTile("billing-spend", "settings", "Spent This Month", state.ComputeSpendUsd, delta: state.ComputeRowsSummary, deltaTone: "neutral", statusLabel: state.ComputeBudgetExceeded ? "Cap reached" : "Active", statusTone: state.ComputeBudgetExceeded ? "error" : "done"),
            MetricTile("billing-cap", "settings", "Monthly Limit", state.ComputeBudgetUsd, delta: capped ? "Hard stop enabled" : "Deployment cap", deltaTone: capped ? "accent" : "neutral", statusLabel: capped ? "Capped" : "Uncapped", statusTone: capped ? "accent" : "neutral"),
            MetricTile("billing-status", "settings", "Headroom", capped ? $"{1d - ratio:P0} left" : "Unlimited", delta: state.ComputeBudgetExceeded ? "Requests paused" : "Normal routing", deltaTone: state.ComputeBudgetExceeded ? "error" : "done", statusLabel: state.ComputeBudgetExceeded ? "Exceeded" : "Healthy", statusTone: state.ComputeBudgetExceeded ? "error" : "done")
        ],
        capped ? new Progress("Monthly spend utilization", ratio, $"{state.ComputeSpendUsd} / {state.ComputeBudgetUsd}", ShowError: state.ComputeBudgetExceeded) : null
    ]);

    private static double ParseUsd(string? formatted)
        => !string.IsNullOrWhiteSpace(formatted) && double.TryParse(formatted.Trim().TrimStart('$'), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? Math.Max(0d, parsed) : 0d;

    private static Node CapButton(ModelsBillingSettingsState state, long micros, string label)
    {
        var selected = state.MonthlyBudgetMicros == micros;
        return (selected ? PrimaryButton($"Set {label} cap", "gauge") : Button($"Set {label} cap", "gauge"))
            .Key($"billing-cap-{label.TrimStart('$')}").Small().Style(OsMixStyles.FilterPill(selected)).Guard(SettingsRules.ValidateBudget(micros)).Sends(new SettingsSetBudget(micros));
    }

    internal sealed record CloudSubscriptionSyncView(string TierLabel, string StatusLabel, string QuotaSummary, string UsagePercentLabel)
    {
        public static CloudSubscriptionSyncView FromState(ModelsBillingSettingsState state)
        {
            var vars = state.Variables ?? [];
            var tier = vars.FirstOrDefault(static v => v.Key == "cloud.billing.tier")?.Value ?? "Free";
            var remainingRaw = vars.FirstOrDefault(static v => v.Key == "cloud.billing.quota_remaining_micros")?.Value;
            var ratioRaw = vars.FirstOrDefault(static v => v.Key == "cloud.billing.usage_ratio")?.Value;
            var ratio = double.TryParse(ratioRaw, NumberStyles.Float, CultureInfo.InvariantCulture, out var r) ? Math.Clamp(r, 0d, 1d) : 0d;
            var remaining = long.TryParse(remainingRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var m) ? SettingsRules.FormatUsd(m) : "$0.00";
            var status = ratio >= 1.0d ? "Hard stop (BYO fallback)" : (ratio >= 0.8d ? "Soft warning (80%+)" : "Entitled");
            return new CloudSubscriptionSyncView($"Tier: {tier}", status, $"Remaining quota: {remaining}", $"{ratio:P0} used");
        }
    }
}
