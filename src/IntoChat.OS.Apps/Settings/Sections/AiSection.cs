using System.Globalization;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Apps.Settings.Model;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI.Connections;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Flutter.Compute;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using IntoChat.OS.Modules.Web;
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
        "keys" => SettingsPageRenderer.Render(KeysPage(context), context),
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
            return SettingsPageRenderer.Render(LocalServerPage(context), context);
        }

        var state = context.App.Models;
        return SettingsPageRenderer.Render(
            SelectedTab(subPage) switch
            {
                "providers" => ModelsShell(ProvidersGroups(state), subPage),
                "voice" => ModelsShell([VoiceRolesAndPersonaGroup(context)], subPage),
                "web-tools" => ModelsShell([WebSearchGroup(state), SearchKeysGroup(state)], subPage),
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

    private static SettingsGroupModel VoiceRolesAndPersonaGroup(SettingsContext context) => SettingsFields.Group(
        "voice",
        "Voice & call pipeline",
        context,
        [
            VoiceField(context.App.Models),
            RoleField(context, ModelRole.Hear, "Captioning & speech-to-text (Hear)", "Transcribes every speaker in 1:1 and group calls into live captions and call memory."),
            RoleField(context, ModelRole.Speak, "Spoken replies (Speak)", "Synthesizes Ino's voice in group calls, local setups, and DGX Spark."),
            RoleField(context, ModelRole.Talk, "1:1 native speech-to-speech (Talk · optional)", "Direct voice-to-voice model for 1:1 owner calls; leave unset to use Hear + Conversation + Speak."),
        ],
        description: "Group calls and local/DGX nodes use Hear + Conversation + Speak so Ino keeps all tools, rules, and memory.");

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

    private static ChoiceField RoleField(SettingsContext context, ModelRole role, string label, string help)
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

    private static ChoiceField VoiceField(ModelsBillingSettingsState state) => new(
        "models:voice",
        "Ino's voice",
        "Used in calls and read-aloud.",
        SettingsControls.VoicePersona,
        SettingsControls.ResolveVoicePersona(state),
        VoiceOptions(state),
        Managed: SettingsRules.IsManaged(state.Variables, SettingsControls.VoicePersona));

    private static bool InstallsAllowed(ModelsBillingSettingsState state) => !state.IsCloudTopology;

    private static IReadOnlyList<SettingsGroupModel> ProvidersGroups(ModelsBillingSettingsState state) =>
        InstallsAllowed(state)
            ? [InferenceNodesGroup(state), ProvidersGroup(state), InstallsGroup(state)]
            : [InferenceNodesGroup(state), ProvidersGroup(state)];

    private static SettingsGroupModel InferenceNodesGroup(ModelsBillingSettingsState state)
    {
        var nodes = state.InferenceNodes ?? [];
        var rows = new List<SettingsRowModel>(nodes.Length + 1);
        foreach (var node in nodes)
        {
            var (kind, badge) = node.Status switch
            {
                ConnectionStatus.Connected => (StatusKind.Done, $"Connected · {node.Models.Length} models"),
                ConnectionStatus.Expired => (StatusKind.NeedsYou, "Auth expired"),
                ConnectionStatus.Failing => (StatusKind.Error, string.IsNullOrWhiteSpace(node.Detail) ? "Unreachable" : $"Failing · {node.Detail}"),
                _ => (StatusKind.Idle, "Disconnected"),
            };
            rows.Add(new SettingsRowModel(
                $"models:node:{node.ConnectionId}",
                node.Title,
                $"{node.Endpoint} · {node.Capabilities}",
                Control: _ => HStack(Space.Sm)[
                    StatusPill(kind, badge),
                    SoftButton("Probe", Icons.RefreshCw)
                        .Key($"models:node-probe:{node.ConnectionId}")
                        .Small()
                        .Sends(new SettingsProbeConnection(IInferenceConnection.ConnectorId, node.ConnectionId)),
                    DangerButton("Disconnect", Icons.Trash2)
                        .Key($"models:node-disconnect:{node.ConnectionId}")
                        .Small()
                        .Sends(new SettingsDisconnectConnection(IInferenceConnection.ConnectorId, node.ConnectionId))
                ]));
        }

        rows.Add(new SettingsRowModel(
            "models:node:add",
            "Connect NVIDIA DGX Spark or OpenAI-compatible server",
            "Attach vLLM, NVIDIA NIM / Riva, Ollama, or llama.cpp over LAN or Tailscale with an optional vault-sealed Bearer key.",
            Below: ctx => SettingsControls.InferenceNodeAddFormControl(ctx.Children, state)));

        return new SettingsGroupModel(
            "inference-nodes",
            "Cluster & LAN inference nodes (DGX Spark · vLLM · NIM)",
            rows,
            Description: "Probe discovers /v1/models (including newly fine-tuned LoRA adapters) and makes them available across Chat, Think, Embed, Hear, and Speak.");
    }

    private static SettingsGroupModel ProvidersGroup(ModelsBillingSettingsState state)
    {
        var providers = state.Providers is { Length: > 0 } ? state.Providers : SettingsProviderProjection.DefaultProviders(state);
        var hardwareLine = !state.IsCloudTopology && state.Device is { Hardware: { } hw }
            ? SettingsProviderProjection.FormatHardwareLine(hw)
            : null;
        var rows = new List<SettingsRowModel>(providers.Length + 1);
        if (!string.IsNullOrWhiteSpace(hardwareLine))
        {
            rows.Add(new SettingsRowModel("models:hardware", "This PC", hardwareLine));
        }
        foreach (var provider in providers)
        {
            var isReady = provider.Status.StartsWith("Ready", StringComparison.Ordinal);
            var credDesc = ProviderCredentialCatalog.All.FirstOrDefault(c =>
                string.Equals(c.Id, provider.Provider.ToString(), StringComparison.OrdinalIgnoreCase));
            var source = credDesc is not null ? ProviderCredentialCatalog.ResolveSource(state, credDesc) : CredentialSource.Unset;

            rows.Add(new SettingsRowModel(
                $"models:provider:{provider.Label}",
                provider.Label,
                credDesc?.ModelsSummary,
                Control: _ => StatusPill(isReady ? StatusKind.Done : StatusKind.Idle, provider.Status),
                Below: credDesc is not null
                    ? ctx => SettingsControls.ProviderKeyInlineForm(ctx.Children, state, credDesc, hasVaultKey: source == CredentialSource.Vault)
                    : null,
                Icon: provider.Icon));
        }

        return new SettingsGroupModel("providers", "Cloud & on-device runtimes", rows,
            Description: "Paste a provider API key right inline to seal it into this brain's vault and unlock its models immediately.");
    }

    private static SettingsGroupModel InstallsGroup(ModelsBillingSettingsState state)
    {
        var deviceModels = state.Device?.Models ?? [];
        var installQueue = state.Device?.Queue ?? [];
        var rows = new List<SettingsRowModel>(deviceModels.Length + installQueue.Length + 2);
        foreach (var deviceModel in deviceModels)
        {
            var sizeGiB = deviceModel.Card.Bytes is { } b && b > 0
                ? string.Create(CultureInfo.InvariantCulture, $" · {b / (1024d * 1024d * 1024d):0.##} GB")
                : string.Empty;
            rows.Add(new SettingsRowModel(
                $"models:catalog:{deviceModel.Card.Id.Value}",
                deviceModel.Card.Name,
                $"{deviceModel.Card.Id.Value} · {deviceModel.Runtime.Value}{sizeGiB} · Fit: {deviceModel.Fit}",
                Control: _ => StatusPill(InstallStatusKind(deviceModel.State), deviceModel.State.ToString())));
        }

        if (installQueue.Length > 0)
        {
            foreach (var install in installQueue)
            {
                var label = KnownModels.Find(install.Model.Value)?.Name ?? install.Model.Value;
                rows.Add(new SettingsRowModel(
                    $"models:install:{install.Model.Value}",
                    label,
                    install.Runtime.Value,
                    Control: _ => StatusPill(InstallStatusKind(install.State), FormatInstallStatus(install))));
            }
        }
        else if (deviceModels.Length == 0)
        {
            rows.Add(new SettingsRowModel("models:install:none", "No model installs in progress."));
        }
        rows.Add(new SettingsRowModel("models:install:form", "Install a local model",
            Below: _ => SettingsControls.InstallModelForm(state)));

        return new SettingsGroupModel("installs", "Local installs", rows);
    }
    private static SettingsGroupModel WebSearchGroup(ModelsBillingSettingsState state)
    {
        var selectedProvider = SettingsControls.ResolveWebSearchProvider(state);
        var rows = new List<SettingsRowModel>
        {
            new("web:provider", "Web search provider", "External pages and MCP results are fenced as untrusted content.",
                Below: ctx => SettingsControls.InlineComboBox(ctx.Children, state.Variables, SettingsControls.WebSearchProvider, "Web search provider", selectedProvider,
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
            rows.Add(new SettingsRowModel("web:searxng-url", "SearXNG endpoint",
                Below: ctx => SettingsControls.SearxngUrlForm(state, ctx.App.Status, ctx.App.LastRejection)));
        }

        return new SettingsGroupModel("web-search", "Web search", rows,
            Description: "Choose how Ino searches the web. External pages and MCP results are fenced as untrusted content.");
    }

    private static SettingsGroupModel SearchKeysGroup(ModelsBillingSettingsState state)
    {
        var braveConfigured = SettingsProviderProjection.IsSecretConfigured(state, "BRAVE_API_KEY");
        var tavilyConfigured = SettingsProviderProjection.IsSecretConfigured(state, "TAVILY_API_KEY");
        return new SettingsGroupModel("search-keys", "Search API keys",
        [
            new SettingsRowModel("web:brave", "Brave Search", "BRAVE_API_KEY · ≈ $5 / 1k",
                Control: _ => StatusPill(braveConfigured ? StatusKind.Done : StatusKind.Idle, braveConfigured ? "Configured" : "Not set")),
            new SettingsRowModel("web:tavily", "Tavily", "TAVILY_API_KEY · 1k free / month",
                Control: _ => StatusPill(tavilyConfigured ? StatusKind.Done : StatusKind.Idle, tavilyConfigured ? "Configured" : "Not set")),
            new SettingsRowModel("web:manage", "Keys & MCP",
                Below: _ => HStack(Space.Sm)[
                    SoftButton("API keys & vault", Icons.KeyRound)
                        .Key("models:open-keys")
                        .Small()
                        .Sends(new SettingsNavigate("keys")),
                    SoftButton("Manage MCP servers", "plug")
                        .Key("models:open-connections")
                        .Small()
                        .Sends(new SettingsNavigate("connections"))
                ]),
        ]);
    }

    private static SettingsPageModel LocalServerPage(SettingsContext context)
    {
        var state = context.App.Models;
        var heading = "Local Model Server · Ollama & LM Studio";
        IReadOnlyList<IReadOnlyList<string>> rows =
        [
            ["Server", "Ollama Local Server"],
            ["Endpoint", state.LocalOllamaEndpoint],
            ["Active local model", state.DefaultModel],
            ["Reasoning effort", "Medium · Local execution"],
        ];
        return new SettingsPageModel(
            "detail-local-server",
            heading,
            "Ollama Local Server · Zero-telemetry local inference endpoint.",
            [
                new SettingsGroupModel("details", "AI / local-server",
                [
                    new SettingsRowModel("details:table", heading,
                        Custom: new SettingsCustomField(_ => Table(heading, ["Property", "Value"], rows))),
                ]),
            ],
            BackLabel: "Back to AI",
            Back: _ => Sends(new SettingsGoBack()));
    }

    private static SettingsPageModel KeysPage(SettingsContext context)
    {
        var state = context.App.Models;
        var keyRows = ProviderCredentialCatalog.All.Select(provider =>
        {
            var source = ProviderCredentialCatalog.ResolveSource(state, provider);
            var (statusKind, statusLabel) = source switch
            {
                CredentialSource.Vault => (StatusKind.Done, "Saved in vault"),
                CredentialSource.WorkspaceManaged => (StatusKind.Done, "Workspace managed"),
                _ => (StatusKind.Idle, "Not set"),
            };

            return new SettingsRowModel(
                $"keys:{provider.SecretName}",
                provider.DisplayName,
                provider.ModelsSummary,
                Control: _ => StatusPill(statusKind, statusLabel),
                Below: ctx => SettingsControls.ProviderKeyInlineForm(
                    ctx.Children,
                    state,
                    provider,
                    hasVaultKey: source == CredentialSource.Vault));
        }).ToArray();

        var vaultItems = state.ExternalVaults ?? [];
        var connectedVaults = vaultItems.Count(static v => v.Connected);
        var vaultRows = new List<SettingsRowModel>
        {
            new(
                "keys:seal-custom-secret",
                "Personal encrypted vault",
                "Seal any custom secret or token directly into your brain vault; apps only ever receive its secret:// reference.",
                Control: _ => SoftButton("Seal custom secret", Icons.KeyRound)
                    .Key("keys:open-secret-vault")
                    .Small()
                    .WithIntent(IntentKind.OpenWindow, "os://window/secure")),
            new(
                "keys:external-vault",
                "External credential vault",
                connectedVaults > 0
                    ? $"{connectedVaults} provider(s) linked; item references resolve at use."
                    : "Link 1Password Connect or Vaultwarden on the Vault page.",
                Control: _ => SoftButton("Open vault", Icons.KeyRound)
                    .Key("keys:open-vault")
                    .Small()
                    .Sends(new SettingsNavigate(VaultSection.SectionId))),
        };
        foreach (var vault in vaultItems.Where(static v => v.Items.Count > 0))
        {
            IReadOnlyList<string>[] itemTable = [.. vault.Items.Select(static i => (IReadOnlyList<string>)[i.Title, i.VaultName, i.Category])];
            vaultRows.Add(new SettingsRowModel(
                $"keys:vault-table:{vault.Provider}",
                $"{vault.Title} items",
                Custom: new SettingsCustomField(_ => Table($"{vault.Title} items", ["Item", "Vault", "Category"], itemTable))));
        }

        return new SettingsPageModel(
            "keys",
            "API keys",
            "Use your own provider keys in your encrypted vault, seal custom secrets, or link 1Password Connect / Vaultwarden.",
            [
                new SettingsGroupModel("vault-keys", "Provider keys", keyRows),
                new SettingsGroupModel("credential-vault", "Secret vault", vaultRows),
            ]);
    }

    private static SettingsPageModel BillingPage(SettingsContext context)
    {
        var state = context.App.Models;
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
                        Below: _ => HStack(Space.Sm)[
                            CapButton(state, 10_000_000L, "$10"),
                            CapButton(state, 50_000_000L, "$50"),
                            CapButton(state, 200_000_000L, "$200"),
                            Button("Inherit deployment cap", "gauge")
                                .Key("billing-cap-inherit")
                                .Small()
                                .Style(OsMixStyles.FilterPill(state.MonthlyBudgetMicros <= 0))
                                .Guard(SettingsRules.ValidateBudget(0))
                                .Sends(new SettingsSetBudget(0)),
                            SoftButton("Usage details", "wallet")
                                .Key("billing-open-usage")
                                .Small()
                                .WithIntent(IntentKind.OpenWindow, UsageDetailsUri)
                        ]),
                ]),
            ]);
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

    private static ComboBoxOption[] VoiceOptions(ModelsBillingSettingsState state) => state.IsCloudTopology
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
}

public sealed record SettingsModelChoice(
    string Id,
    string Label,
    bool Available = true,
    string? Reason = null);

public sealed record SettingsRoleRow(
    ModelRole Role,
    string? Selected,
    SettingsModelChoice[] Choices);

public sealed record SettingsProviderRow(
    AiProvider Provider,
    string Label,
    string Icon,
    string Status);

/// <summary>One external credential-vault provider and what this brain can see from it. A provider with no registered
/// client is still listed as not linked, so the page never hides half the story.</summary>
public sealed record CredentialVaultStatus(
    CredentialVaultProvider Provider,
    string Title,
    string ConfigSection,
    string Scheme,
    string Detail,
    bool Connected,
    IReadOnlyList<VaultItemSummary> Items);

public sealed record ModelsBillingSettingsState(
    string DefaultModel = "",
    SettingsRoleRow[]? Roles = null,
    SettingsProviderRow[]? Providers = null,
    string LocalOllamaEndpoint = IntoChatOSNames.LocalOllamaEndpoint,
    DeviceView? Device = null,
    bool AllowClientCodeSandbox = false,
    string? ReasoningEffort = null,
    string? VoicePersona = null,
    string? WebSearchProvider = null,
    string? WebSearxngUrl = null,
    string ComputeSpendUsd = "$0.00",
    long MonthlyBudgetMicros = ComputeState.DefaultMonthlyBudgetMicros,
    bool ComputeBudgetExceeded = false,
    string ComputeRowsSummary = "0 model(s) metered",
    IReadOnlyDictionary<string, bool>? SecretStatuses = null,
    IReadOnlyList<UserVariableEntry>? Variables = null,
    IReadOnlyList<CredentialVaultStatus>? ExternalVaults = null,
    bool IsCloudTopology = false,
    InferenceNodeView[]? InferenceNodes = null)
{
    public ModelsBillingSettingsState()
        : this(AllowClientCodeSandbox: ClientComputeConsentPolicy.DefaultAllowClientCodeSandboxForCurrentPlatform())
    {
    }

    public string DefaultModel { get; init; } = DefaultModel ?? string.Empty;

    [JsonIgnore]
    public string ComputeBudgetUsd => MonthlyBudgetMicros > 0 ? SettingsRules.FormatUsd(MonthlyBudgetMicros) : "Uncapped";

    [Invariant("Monthly compute budget cap is non-negative and within platform bounds."), JsonIgnore]
    public Rule ValidBudgetCapInvariant => SettingsRules.ValidateBudget(MonthlyBudgetMicros);

    public Decision<ModelsBillingSettingsState> ApplyBudgetCap([Sample(50_000_000L, 0L, 500_000L)] long monthlyBudgetMicros)
    {
        if (Decision.Check("set-budget", SettingsRules.ValidateBudget(monthlyBudgetMicros)) is { } rejected) { return rejected; }
        return Decision.Accept(this with
        {
            MonthlyBudgetMicros = monthlyBudgetMicros,
        });
    }

    [IgnoreExplore]
    public ModelsBillingSettingsState WithUserVariables(UserSettingsState? user)
    {
        if (user is null) { return this; }
        var vars = (user.Variables ?? []).Where(static v => !string.IsNullOrWhiteSpace(v.Key)).ToArray();
        return this with
        {
            DefaultModel = string.IsNullOrWhiteSpace(user.DefaultModel) ? DefaultModel : user.DefaultModel.Trim(),
            Variables = vars,
            AllowClientCodeSandbox = SettingsRules.ResolveStoredBool(vars, ClientComputeConsentPolicy.SettingsVariableKey, AllowClientCodeSandbox),
            ReasoningEffort = SettingsControls.TryNormalizeReasoningEffort(vars.FirstOrDefault(v => v.Key == SettingsControls.ReasoningEffortVariable)?.Value) ?? ReasoningEffort,
            VoicePersona = SettingsControls.TryNormalizeVoicePersona(vars.FirstOrDefault(v => v.Key == SettingsControls.VoicePersonaVariable)?.Value) ?? VoicePersona,
        };
    }

    [IgnoreExplore]
    public ModelsBillingSettingsState WithCatalog(
        (SettingsRoleRow[] Roles, SettingsProviderRow[] Providers, string? AutomaticModel, string LocalEndpoint, DeviceView? Device) info,
        bool useAutoModel = false,
        DeviceView? deviceOverride = null) => this with
        {
            DefaultModel = useAutoModel && !string.IsNullOrWhiteSpace(info.AutomaticModel) ? info.AutomaticModel : DefaultModel,
            Roles = info.Roles.Length > 0 ? info.Roles : Roles,
            Providers = info.Providers.Length > 0 ? info.Providers : Providers,
            LocalOllamaEndpoint = info.LocalEndpoint,
            Device = deviceOverride ?? info.Device ?? Device,
        };

    [IgnoreExplore]
    public ModelsBillingSettingsState WithCompute(ComputeState? compute)
    {
        if (compute is null) { return this; }
        return this with
        {
            ComputeSpendUsd = SettingsRules.FormatUsd(compute.SpentMicros),
            MonthlyBudgetMicros = compute.MonthlyBudgetMicros,
            ComputeBudgetExceeded = compute.BudgetExceeded,
            ComputeRowsSummary = $"{compute.Rows.Length} model(s) metered",
        };
    }
}
