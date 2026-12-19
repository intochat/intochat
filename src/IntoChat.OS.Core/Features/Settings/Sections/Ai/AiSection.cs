using System.Globalization;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Apps.Settings.Model;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings.Sections;

/// <summary>AI models, providers, voice, web tools, API keys and billing: one page with four tabs.</summary>
internal sealed class AiSection : ISettingsSection
{
    // Usage is folded into billing (the launcher hides it); the full 30-day breakdown still opens as app.usage.
    internal const string UsageDetailsUri = "os://window/open?app=usage";

    private static readonly string[] Tabs = ["models", "providers", "voice", "web-tools"];

    public IReadOnlyList<string> Pages => ["models", "keys", "billing"];

    public Node Render(string pageId, SettingsContext context) => pageId switch
    {
        "keys" => SettingsPageRenderer.Render(AiProvidersSubpage.KeysPage(context), context),
        "billing" => SettingsPageRenderer.Render(BillingPage(context), context),
        _ => RenderModelsPage(context),
    };

    // One tab strip, one page per tab, one page for the roles that are not the main three.
    private static Node RenderModelsPage(SettingsContext context)
    {
        var subPage = context.App.SubPage?.Trim().ToLowerInvariant();
        if (string.Equals(subPage, "roles", StringComparison.Ordinal))
        {
            return SettingsPageRenderer.Render(RolesPage(context), context);
        }

        if (string.Equals(subPage, "local-server", StringComparison.Ordinal))
        {
            return SettingsPageRenderer.Render(AiLocalRuntimeSubpage.LocalServerPage(context), context);
        }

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

    private static SettingsPageModel ModelsShell(
        IReadOnlyList<SettingsGroupModel> groups,
        string? subPage) => new(
        "models",
        "AI models",
        "Models, voice and tools.",
        groups,
        Leading: [new SettingsCustomField(_ => TabStrip(SelectedTab(subPage)))]);

    private static string SelectedTab(string? subPage)
        => !string.IsNullOrWhiteSpace(subPage) && Tabs.Contains(subPage.Trim().ToLowerInvariant(), StringComparer.Ordinal)
            ? subPage.Trim().ToLowerInvariant()
            : "models";

    private static Node TabStrip(string selectedTab) => HStack(Space.Sm)[
        AiTab("models", "Model roles", selectedTab),
        AiTab("providers", "Compute & providers", selectedTab),
        AiTab("voice", "Voice & calls", selectedTab),
        AiTab("web-tools", "Web & tools", selectedTab)];

    private static Node AiTab(string id, string label, string selectedTab) =>
        (selectedTab == id ? PrimaryButton(label) : Button(label))
            .Key($"models:tab:{id}")
            .Small()
            .Style(OsMixStyles.FilterPill(selectedTab == id))
            .Sends(new SettingsNavigate("models", id))
            .ToNode();

    private static SettingsGroupModel PresetGroup(SettingsContext context) => SettingsFields.Group(
        "preset",
        "Preset",
        context,
        [
            new ChoiceField(
                "models:preset",
                "Start from a preset",
                "Applies one coordinated set of models.",
                SettingsControls.AiStackPreset,
                SettingsControls.ResolveAiStackPreset(context.App.Models),
                [
                    new ComboBoxOption(SettingsControls.PresetChineseCost, ModelPreset.ChineseHybridDefault.DisplayName),
                    new ComboBoxOption(SettingsControls.PresetDevDual, ModelPreset.DevDual.DisplayName),
                    new ComboBoxOption(SettingsControls.PresetOpenAiCost, ModelPreset.OpenAiCost.DisplayName),
                    new ComboBoxOption(SettingsControls.PresetCustom, "Custom"),
                ],
                Managed: SettingsRules.IsManaged(context.App.Models.Variables, SettingsControls.AiStackPreset)),
        ]);

    private static SettingsGroupModel ModelsGroup(SettingsContext context) => SettingsFields.Group(
        "ai-main",
        "Models",
        context,
        [
            RoleField(context, ModelRole.Chat, "Conversation", "The model you talk to."),
            RoleField(context, ModelRole.Think, "Hard thinking", "Planning, engineering and long tasks."),
            RoleField(context, ModelRole.Fast, "Quick tasks", "Titles, routing and classification."),
            new ChoiceField(
                "models:reasoning",
                "Reasoning effort",
                "How hard reasoning models think.",
                SettingsControls.ReasoningEffort,
                SettingsControls.ResolveReasoningEffort(context.App.Models),
                [
                    new ComboBoxOption("default", "Default"),
                    new ComboBoxOption("none", "None"),
                    new ComboBoxOption("low", "Low"),
                    new ComboBoxOption("medium", "Medium"),
                    new ComboBoxOption("high", "High"),
                ],
                Managed: SettingsRules.IsManaged(context.App.Models.Variables, SettingsControls.ReasoningEffort)),
        ],
        description: "Only ready models from connected providers, local runtimes, and DGX/OpenAI servers appear in dropdowns.");

    private static SettingsGroupModel MemoryAndMediaRolesGroup(SettingsContext context) => SettingsFields.Group(
        "ai-memory-media",
        "Memory & media roles",
        context,
        [
            RoleField(context, ModelRole.Embed, "Memory embeddings", "Vector indexing and semantic recall across chats, calls, and files."),
            RoleField(context, ModelRole.Image, "Image generation", "Generates images on demand."),
        ]);

    private static SettingsPageModel RolesPage(SettingsContext context) => new(
        "models",
        "Model roles",
        "Every job Ino can send to a model.",
        [
            SettingsFields.Group(
                "roles:language",
                "Language",
                context,
                [
                    RoleField(context, ModelRole.Hear, "Captioning (speech to text)", "Transcribes every person in a call."),
                    RoleField(context, ModelRole.Speak, "Ino's speech (text to speech)", "How Ino sounds when speaking."),
                    RoleField(context, ModelRole.Talk, "Realtime voice", "Voice-to-voice conversation."),
                ]),
            SettingsFields.Group(
                "roles:other",
                "Memory and images",
                context,
                [
                    RoleField(context, ModelRole.Embed, "Memory recall", "Finds related memory."),
                    RoleField(context, ModelRole.Image, "Images", "Generates images."),
                ]),
        ],
        BackLabel: "Back to AI models",
        Back: _ => Sends(new SettingsGoBack()));

    internal static ChoiceField RoleField(SettingsContext context, ModelRole role, string label, string help)
    {
        var state = context.App.Models;
        var rolesByKey = (state.Roles ?? []).ToDictionary(static row => row.Role);
        var row = rolesByKey.TryGetValue(role, out var existing) ? existing : SettingsProviderProjection.DefaultRoleRow(role, state);
        var selected = row.Selected ?? (role == ModelRole.Chat ? state.DefaultModel : null);
        // Only show ready models in dropdowns (plus the currently selected ID if any, without noisy "· Not configured" spam on every option).
        var readyChoices = row.Choices.Where(c => c.Available || string.Equals(c.Id, selected, StringComparison.OrdinalIgnoreCase)).ToArray();
        var visibleChoices = readyChoices.Length > 0 ? readyChoices : row.Choices;
        var options = visibleChoices
            .Select(static choice => new ComboBoxOption(
                choice.Id,
                !choice.Available && !string.IsNullOrWhiteSpace(choice.Reason) ? $"{choice.Label} · {choice.Reason}" : choice.Label))
            .ToArray();
        var key = SettingsControls.RoleKey(role);
        return new ChoiceField(
            $"models:role:{role}",
            label,
            help,
            key,
            selected,
            options,
            Managed: SettingsRules.IsManaged(state.Variables, key));
    }

    private static SettingsPageModel BillingPage(SettingsContext context)
    {
        var state = context.App.Models;
        var capped = state.MonthlyBudgetMicros > 0;
        var ratio = capped && state.MonthlyBudgetMicros > 0
            ? Math.Clamp(ParseUsd(state.ComputeSpendUsd) / (state.MonthlyBudgetMicros / 1_000_000d), 0d, 1d)
            : 0d;

        var summary = new SettingsCustomField(_ => VStack(Space.Sm)[
            Grid(3, Space.Sm)[
                MetricTile("billing-spend", "settings", "Spent This Month", state.ComputeSpendUsd, delta: state.ComputeRowsSummary, deltaTone: "neutral", statusLabel: state.ComputeBudgetExceeded ? "Cap reached" : "Active", statusTone: state.ComputeBudgetExceeded ? "error" : "done"),
                MetricTile("billing-cap", "settings", "Monthly Limit", state.ComputeBudgetUsd, delta: capped ? "Hard stop enabled" : "Deployment cap", deltaTone: capped ? "accent" : "neutral", statusLabel: capped ? "Capped" : "Uncapped", statusTone: capped ? "accent" : "neutral"),
                MetricTile("billing-status", "settings", "Headroom", capped ? $"{1d - ratio:P0} left" : "Unlimited", delta: state.ComputeBudgetExceeded ? "Requests paused" : "Normal routing", deltaTone: state.ComputeBudgetExceeded ? "error" : "done", statusLabel: state.ComputeBudgetExceeded ? "Exceeded" : "Healthy", statusTone: state.ComputeBudgetExceeded ? "error" : "done")
            ],
            capped
                ? new Progress("Monthly spend utilization", ratio, $"{state.ComputeSpendUsd} / {state.ComputeBudgetUsd}", ShowError: state.ComputeBudgetExceeded)
                : null
        ]);

        return new SettingsPageModel(
            "billing",
            "Billing",
            "Credits and the monthly spend limit.",
            [
                new SettingsGroupModel("spending", "Spending",
                [
                    new SettingsRowModel("bill-credits", "Spent this month", state.ComputeRowsSummary,
                        Control: _ => Text(state.ComputeSpendUsd).Tabular()),
                    new SettingsRowModel("bill-limit", "Monthly spend limit",
                        state.ComputeBudgetExceeded ? "Cap reached" : "Within the cap",
                        Control: _ => Text(state.ComputeBudgetUsd).Tabular()),
                    new SettingsRowModel("billing:caps", "Change the cap",
                        "Cloud model requests stop at this amount each month.",
                        Below: _ => OverflowSafeActionRow(
                        [
                            CapButton(state, 10_000_000L, "$10"),
                            CapButton(state, 50_000_000L, "$50"),
                            CapButton(state, 200_000_000L, "$200"),
                            Button("Inherit deployment cap", "gauge")
                                .Key("billing-cap-inherit")
                                .Small()
                                .Style(OsMixStyles.FilterPill(state.MonthlyBudgetMicros <= 0))
                                .Guard(SettingsRules.ValidateBudget(0))
                                .Sends(new SettingsSetBudget(0))
                                .ToNode(),
                            SoftButton("Usage details", "wallet")
                                .Key("billing-open-usage")
                                .Small()
                                .WithIntent(IntentKind.OpenWindow, UsageDetailsUri)
                                .ToNode(),
                        ], maxVisible: 4, automationName: "Monthly budget cap presets")),
                ]),
            ],
            Leading: [summary]);
    }

    private static double ParseUsd(string? formatted)
    {
        if (string.IsNullOrWhiteSpace(formatted))
        {
            return 0d;
        }

        return double.TryParse(formatted.Trim().TrimStart('$'), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? Math.Max(0d, parsed)
            : 0d;
    }

    private static Node CapButton(ModelsBillingSettingsState state, long micros, string label)
    {
        var selected = state.MonthlyBudgetMicros == micros;
        return (selected ? PrimaryButton($"Set {label} cap", "gauge") : Button($"Set {label} cap", "gauge"))
            .Key($"billing-cap-{label.TrimStart('$')}")
            .Small()
            .Style(OsMixStyles.FilterPill(selected))
            .Guard(SettingsRules.ValidateBudget(micros))
            .Sends(new SettingsSetBudget(micros));
    }
}
