using System.Globalization;
using DigitalBrain.UI;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Web;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings;

/// <summary>
/// Bounded section renderer for AI Models, local runtimes, model roles,
/// local server subpage, and Web &amp; Tools subpage.
/// </summary>
internal static class SettingsModelsAndWebView
{
    public static Node RenderModelsSection(ModelsBillingSettingsState state, string? subPage, SettingsChildren children)
    {
        if (string.Equals(subPage, "web-tools", StringComparison.OrdinalIgnoreCase))
        {
            return RenderWebToolsSubPage(state, children);
        }

        if (string.Equals(subPage, "local-server", StringComparison.OrdinalIgnoreCase))
        {
            return SettingsViewRenderer.DetailSubPage(
                "AI / local-server",
                "Local Model Server · Ollama & LM Studio",
                "Ollama Local Server · Zero-telemetry local inference endpoint.",
                [
                    ["Server", "Ollama Local Server"],
                    ["Endpoint", state.LocalOllamaEndpoint],
                    ["Active local model", state.DefaultModel],
                    ["Reasoning effort", "Medium · Local execution"],
                ],
                "back-to-ai-models",
                "Back to AI");
        }

        var providers = state.Providers is { Length: > 0 } ? state.Providers : SettingsProviderProjection.DefaultProviders(state);
        var hardwareLine = !state.IsCloudTopology && state.Device is { Hardware: { } hw }
            ? SettingsProviderProjection.FormatHardwareLine(hw)
            : null;
        var providerRows = new List<Node>(providers.Length);
        if (!string.IsNullOrWhiteSpace(hardwareLine))
        {
            providerRows.Add(SettingRow("models:hardware", "This PC", hardwareLine));
        }
        foreach (var provider in providers)
        {
            var isReady = provider.Status.StartsWith("Ready", StringComparison.Ordinal);
            var needsKey = !isReady && provider.Status.Contains("API keys", StringComparison.OrdinalIgnoreCase);
            Node control = needsKey
                ? Button("Add API key →", Icons.KeyRound)
                    .Key($"models:provider-add-key:{provider.Provider}")
                    .Small()
                    .Sends(new SettingsNavigate("keys"))
                : StatusPill(isReady ? StatusKind.Done : StatusKind.Idle, provider.Status);
            providerRows.Add(SettingRow(
                $"models:provider:{provider.Label}",
                provider.Label,
                needsKey ? provider.Status : null,
                control: control,
                icon: provider.Icon));
        }

        var deviceModels = state.Device?.Models ?? [];
        var installQueue = state.Device?.Queue ?? [];
        var installRows = new List<Node>(deviceModels.Length + installQueue.Length + 2);
        foreach (var deviceModel in deviceModels)
        {
            var sizeGiB = deviceModel.Card.Bytes is { } b && b > 0
                ? string.Create(CultureInfo.InvariantCulture, $" · {b / (1024d * 1024d * 1024d):0.##} GB")
                : string.Empty;
            installRows.Add(SettingRow(
                $"models:catalog:{deviceModel.Card.Id.Value}",
                deviceModel.Card.Name,
                $"{deviceModel.Card.Id.Value} · {deviceModel.Runtime.Value}{sizeGiB} · Fit: {deviceModel.Fit}",
                control: StatusPill(InstallStatusKind(deviceModel.State), deviceModel.State.ToString())));
        }

        if (installQueue.Length > 0)
        {
            foreach (var install in installQueue)
            {
                var label = KnownModels.Find(install.Model.Value)?.Name ?? install.Model.Value;
                installRows.Add(SettingRow(
                    $"models:install:{install.Model.Value}",
                    label,
                    install.Runtime.Value,
                    control: StatusPill(InstallStatusKind(install.State), FormatInstallStatus(install))));
            }
        }
        else if (deviceModels.Length == 0)
        {
            installRows.Add(SettingRow("models:install:none", "No model installs in progress."));
        }
        installRows.Add(SettingRow("models:install:form", "Install a local model",
            below: SettingsControls.InstallModelForm(children, state)));

        var rolesByKey = (state.Roles ?? []).ToDictionary(static row => row.Role);
        var roleRows = Enum.GetValues<ModelRole>()
            .Select(role =>
            {
                var row = rolesByKey.TryGetValue(role, out var existing) ? existing : SettingsProviderProjection.DefaultRoleRow(role, state);
                var options = row.Choices.Select(static opt =>
                {
                    var label = !opt.Available && !string.IsNullOrWhiteSpace(opt.Reason) ? $"{opt.Label} · {opt.Reason}" : opt.Label;
                    return new ComboBoxOption(opt.Id, label);
                }).ToArray();
                var selected = row.Selected ?? (role == ModelRole.Chat ? state.DefaultModel : null);
                return (Node)SettingRow(
                    $"models:role:{role}",
                    role.ToString(),
                    RoleDescription(role),
                    below: SettingsControls.ComboBox(children, state.Variables, SettingsControls.RoleKey(role), $"{role} — {RoleDescription(role)}", selected, options));
            })
            .ToArray();

        ComboBoxOption[] voiceOptions = state.IsCloudTopology
            ?
            [
                new ComboBoxOption("default", "Default"),
                new ComboBoxOption("marin", "Marin (OpenAI / Foundry)"),
                new ComboBoxOption("cedar", "Cedar (OpenAI / Foundry)"),
                new ComboBoxOption("coral", "Coral (OpenAI / Foundry)"),
                new ComboBoxOption("sage", "Sage (OpenAI / Foundry)"),
                new ComboBoxOption("alloy", "Alloy (OpenAI / Foundry)"),
                new ComboBoxOption("verse", "Verse (OpenAI / Foundry)"),
                new ComboBoxOption("Kore", "Kore (Gemini)"),
                new ComboBoxOption("Puck", "Puck (Gemini)"),
                new ComboBoxOption("Aoede", "Aoede (Gemini)"),
                new ComboBoxOption("Charon", "Charon (Gemini)"),
                new ComboBoxOption("Fenrir", "Fenrir (Gemini)"),
            ]
            :
            [
                new ComboBoxOption("default", "Default"),
                new ComboBoxOption("Heart", "Heart (Local Kokoro · Warm EN)"),
                new ComboBoxOption("Bella", "Bella (Local Kokoro · EN)"),
                new ComboBoxOption("Emma", "Emma (Local Kokoro · British EN)"),
                new ComboBoxOption("George", "George (Local Kokoro · British EN)"),
                new ComboBoxOption("F1", "F1 (Local Supertonic 3 · EN/UK/RU)"),
                new ComboBoxOption("F2", "F2 (Local Supertonic 3 · EN/UK/RU)"),
                new ComboBoxOption("M1", "M1 (Local Supertonic 3 · EN/UK/RU)"),
                new ComboBoxOption("M2", "M2 (Local Supertonic 3 · EN/UK/RU)"),
                new ComboBoxOption("marin", "Marin (OpenAI)"),
                new ComboBoxOption("cedar", "Cedar (OpenAI)"),
                new ComboBoxOption("coral", "Coral (OpenAI)"),
                new ComboBoxOption("sage", "Sage (OpenAI)"),
                new ComboBoxOption("alloy", "Alloy (OpenAI)"),
                new ComboBoxOption("verse", "Verse (OpenAI)"),
                new ComboBoxOption("Kore", "Kore (Gemini)"),
                new ComboBoxOption("Puck", "Puck (Gemini)"),
                new ComboBoxOption("Aoede", "Aoede (Gemini)"),
                new ComboBoxOption("Charon", "Charon (Gemini)"),
                new ComboBoxOption("Fenrir", "Fenrir (Gemini)"),
            ];

        Node[] linkButtons = state.IsCloudTopology
            ?
            [
                PrimaryButton("API keys & vault", Icons.KeyRound)
                    .Key("models:open-keys")
                    .Small()
                    .Sends(new SettingsNavigate("keys")),
                Button("Web & tools", "globe")
                    .Key("models:web-tools")
                    .Small()
                    .Sends(new SettingsNavigate("models", "web-tools")),
                Button("Link local PC (Devices)", "monitor")
                    .Key("models:open-devices")
                    .Small()
                    .Sends(new SettingsNavigate("devices")),
            ]
            :
            [
                PrimaryButton("Local server (Ollama)", "cpu")
                    .Key("models:local-server")
                    .Small()
                    .Sends(new SettingsNavigate("models", "local-server")),
                Button("Web & tools", "globe")
                    .Key("models:web-tools")
                    .Small()
                    .Sends(new SettingsNavigate("models", "web-tools")),
                Button("Configure endpoint sheet", Icons.Sliders)
                    .Key("models:endpoint-sheet")
                    .Small()
                    .Sends(new SettingsNavigate("models", "", "ollama-config")),
                Button("API keys & vault", Icons.KeyRound)
                    .Key("models:open-keys")
                    .Small()
                    .Sends(new SettingsNavigate("keys")),
            ];

        var sections = new List<(string Id, Node Node)>(6);

        sections.Add(("providers", SettingsSection("providers", "Providers", [.. providerRows])));

        if (!state.IsCloudTopology)
        {
            sections.Add(("installs", SettingsSection("installs", "Local installs", [.. installRows])));
        }

        sections.Add(("presets", SettingsSection("presets", "Preset",
        [
            SettingRow(
                "models:preset",
                "Preset",
                "Apply a coordinated set of models in one step.",
                control: SettingsControls.InlineComboBox(
                    children,
                    state.Variables,
                    SettingsControls.AiStackPreset,
                    "Preset",
                    SettingsControls.ResolveAiStackPreset(state),
                    [
                        new ComboBoxOption(SettingsControls.PresetCustom, "Custom"),
                        new ComboBoxOption(SettingsControls.PresetDevDual, "Dev Dual Stack"),
                        new ComboBoxOption(SettingsControls.PresetOpenAiCost, "OpenAI Cost-Effective"),
                        new ComboBoxOption(SettingsControls.PresetChineseCost, "Chinese Cost-Effective"),
                    ])),
        ])));

        sections.Add(("roles", SettingsSection("roles", "Roles", roleRows)));
        sections.Add(("inference-voice", SettingsSection("inference-voice", "Voice and reasoning",
        [
            SettingRow("models:reasoning", "Reasoning effort", "How hard reasoning models think.",
                control: SettingsControls.InlineComboBox(children, state.Variables, SettingsControls.ReasoningEffort, "Reasoning effort", SettingsControls.ResolveReasoningEffort(state),
                [
                    new ComboBoxOption("default", "Default"),
                    new ComboBoxOption("none", "None"),
                    new ComboBoxOption("low", "Low"),
                    new ComboBoxOption("medium", "Medium"),
                    new ComboBoxOption("high", "High"),
                ])),
            SettingRow("models:voice", "Voice", "The voice you hear in calls.",
                control: SettingsControls.InlineComboBox(children, state.Variables, SettingsControls.VoicePersona, "Voice persona", SettingsControls.ResolveVoicePersona(state), voiceOptions)),
        ])));
        sections.Add(("links", SettingsSection("links", "More",
        [
            SettingRow("models:links-row", state.IsCloudTopology ? "API keys, web search & paired devices" : "Local server, web search & keys",
                below: HStack(Space.Sm)[linkButtons]),
        ])));

        var selectedTab = string.IsNullOrWhiteSpace(subPage) ? string.Empty : subPage.Trim().ToLowerInvariant();
        var visibleIds = selectedTab switch
        {
            "providers" => new[] { "providers", "installs" },
            "voice" => ["inference-voice"],
            "models" => ["presets", "roles", "links"],
            _ => null,
        };
        var visible = visibleIds is null
            ? sections.Select(static section => section.Node)
            : sections.Where(section => visibleIds.Contains(section.Id, StringComparer.Ordinal)).Select(static section => section.Node);
        var tabs = SettingsSection("ai-tabs", string.Empty,
        [
            SettingRow("models:tabs", string.Empty,
                below: HStack(Space.Sm)[
                    AiTab("models", "Models", selectedTab),
                    AiTab("providers", "Providers", selectedTab),
                    AiTab("voice", "Voice", selectedTab),
                    Button("Web & tools", "globe")
                        .Key("models:tab:web")
                        .Small()
                        .Sends(new SettingsNavigate("models", "web-tools"))
                ]),
        ]);

        return SettingsPage(
            "models",
            "AI models",
            [tabs, .. visible],
            line: "Models, providers, voice and web tools.");
    }

    private static Node AiTab(string id, string label, string selectedTab) =>
        (selectedTab == id ? PrimaryButton(label) : Button(label))
            .Key($"models:tab:{id}")
            .Small()
            .Style(OsMixStyles.FilterPill(selectedTab == id))
            .Sends(new SettingsNavigate("models", id))
            .ToNode();

    private static Node RenderWebToolsSubPage(ModelsBillingSettingsState state, SettingsChildren children)
    {
        var selectedProvider = SettingsControls.ResolveWebSearchProvider(state);
        var braveConfigured = SettingsProviderProjection.IsSecretConfigured(state, "BRAVE_API_KEY");
        var tavilyConfigured = SettingsProviderProjection.IsSecretConfigured(state, "TAVILY_API_KEY");

        var searchRows = new List<Node>
        {
            SettingRow("web:provider", "Web search provider", "External pages and MCP results are fenced as untrusted content.",
                below: SettingsControls.ComboBox(children, state.Variables, SettingsControls.WebSearchProvider, "Web search provider", selectedProvider,
                [
                    new ComboBoxOption(nameof(SearchProvider.Off), "Off"),
                    new ComboBoxOption(nameof(SearchProvider.Searxng), "SearXNG — free"),
                    new ComboBoxOption(nameof(SearchProvider.Brave), "Brave — ≈ $5 / 1k"),
                    new ComboBoxOption(nameof(SearchProvider.Tavily), "Tavily — 1k free / month"),
                    new ComboBoxOption(nameof(SearchProvider.Native), "Chat model's own search — billed by the provider"),
                ])),
        };
        if (string.Equals(selectedProvider, nameof(SearchProvider.Searxng), StringComparison.OrdinalIgnoreCase))
        {
            searchRows.Add(SettingRow("web:searxng-url", "SearXNG endpoint",
                below: SettingsControls.SearxngUrlForm(children, state)));
        }

        return SettingsPage(
            "models-web-tools",
            "AI / Web & tools",
            [
                SettingsSection("web-search", "Web search", [.. searchRows],
                    description: "Choose how Ino searches the web. External pages and MCP results are fenced as untrusted content."),
                SettingsSection("search-keys", "Search API keys",
                [
                    SettingRow("web:brave", "Brave Search", "BRAVE_API_KEY · ≈ $5 / 1k",
                        control: StatusPill(braveConfigured ? StatusKind.Done : StatusKind.Idle, braveConfigured ? "Configured" : "Not set")),
                    SettingRow("web:tavily", "Tavily", "TAVILY_API_KEY · 1k free / month",
                        control: StatusPill(tavilyConfigured ? StatusKind.Done : StatusKind.Idle, tavilyConfigured ? "Configured" : "Not set")),
                    SettingRow("web:manage", "Keys & MCP",
                        below: HStack(Space.Sm)[
                            Button("API keys & vault", Icons.KeyRound)
                                .Key("models:open-keys")
                                .Small()
                                .Sends(new SettingsNavigate("keys")),
                            Button("Manage MCP servers", "plug")
                                .Key("models:open-connections")
                                .Small()
                                .Sends(new SettingsNavigate("connections"))
                        ]),
                ]),
            ],
            line: "Web search provider, search API keys, and connected MCP tool servers.",
            backLabel: "Back to AI",
            back: Sends(new SettingsGoBack()));
    }

    private static string FormatInstallStatus(Install install)
    {
        var pct = (int)Math.Floor(Math.Clamp(install.Percent, 0d, 100d));
        return install.State switch
        {
            InstallState.Queued => "Queued",
            InstallState.Downloading => string.Create(CultureInfo.InvariantCulture, $"Downloading {pct}%"),
            InstallState.Verifying => "Verifying",
            InstallState.Ready => "Ready",
            InstallState.Loaded => "Loaded",
            InstallState.Failed => string.IsNullOrWhiteSpace(install.Error) ? "Failed" : $"Failed · {install.Error}",
            InstallState.Cancelled => "Cancelled",
            _ => install.State.ToString(),
        };
    }

    private static StatusKind InstallStatusKind(InstallState state) => state switch
    {
        InstallState.Ready or InstallState.Loaded => StatusKind.Done,
        InstallState.Queued or InstallState.Downloading or InstallState.Verifying => StatusKind.Working,
        InstallState.Failed => StatusKind.Error,
        _ => StatusKind.Idle,
    };

    private static string RoleDescription(ModelRole role) => role switch
    {
        ModelRole.Chat => "Default conversation",
        ModelRole.Think => "Hard tasks, Engineer, planning",
        ModelRole.Fast => "Titles, routing, System One",
        ModelRole.Hear => "Speech → text",
        ModelRole.Speak => "Text → speech",
        ModelRole.Talk => "Realtime voice-to-voice",
        ModelRole.Embed => "Memory recall",
        ModelRole.Image => "Image generation",
        _ => role.ToString(),
    };
}
