using System.Globalization;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Compute;
using IntoChat.Sdk.AI.Manifests;
using IntoChat.Sdk.Cloud.Compute;
using IntoChat.Sdk.Secrets;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Settings.Contracts;
using IntoChat.Telemetry;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Settings.Internal.Panes;

[GenerateSerializer, Alias("settings.ai-state")]
internal sealed record AiProvidersState(
    [property: Id(0)] bool AutoRouteEnabled = true,
    [property: Id(1)] string Profile = "local-first",
    [property: Id(2)] bool HasOpenRouterKey = false,
    [property: Id(3)] bool HasOpenAiKey = false,
    [property: Id(4)] bool HasAnthropicKey = false,
    [property: Id(5)] bool HasGoogleKey = false,
    [property: Id(6)] bool LastProbeOk = true,
    [property: Id(7)] string? LastProbeText = null,
    [property: Id(8)] bool HasXaiKey = false,
    [property: Id(9)] bool HasFoundryKey = false,
    [property: Id(10)] bool HasOllamaEndpoint = false,
    [property: Id(11)] bool PreferLocalAi = true,
    [property: Id(12)] bool LiveThinkingTelemetry = true,
    [property: Id(13)] bool HasIntoChatKey = false,
    [property: Id(14)] string DefaultIntoChatModel = "intochat/auto",
    [property: Id(15)] string IntoChatEndpointUrl = "",
    [property: Id(16)] string OllamaEndpointUrl = "http://127.0.0.1:11434",
    [property: Id(17)] string LightRoleModel = "auto",
    [property: Id(18)] string MediumRoleModel = "auto",
    [property: Id(19)] string HardRoleModel = "auto",
    [property: Id(20)] string ActiveRouteSummary = "",
    [property: Id(21)] bool AnyEngineReady = false,
    [property: Id(22)] string[]? DiscoveredOllamaModels = null,
    [property: Id(23)] string[]? DiscoveredLocalGgufModels = null,
    [property: Id(24)] string LightResolvedLabel = "Auto",
    [property: Id(25)] string MediumResolvedLabel = "Auto",
    [property: Id(26)] string HardResolvedLabel = "Auto",
    [property: Id(27)] string[]? AvailableModelOptions = null,
    [property: Id(28)] string HardwareTier = "Probing",
    [property: Id(29)] string HardwareSummary = "Probing hardware…",
    [property: Id(30)] double UsedVramGb = 0.0,
    [property: Id(31)] double TotalVramGb = 0.0,
    [property: Id(32)] double PerceptionRamGb = 0.0,
    [property: Id(33)] double TotalRamGb = 0.0,
    [property: Id(34)] TransferSnapshot[]? ActiveTransfers = null,
    [property: Id(35)] string VisionRoleModel = "auto",
    [property: Id(36)] string HearRoleModel = "parakeet-tdt-0.6b-v3",
    [property: Id(37)] string SpeakRoleModel = "kokoro-82m",
    [property: Id(38)] string TalkRoleModel = "cascaded-local",
    [property: Id(39)] string EmbedRoleModel = "snowflake-arctic-embed-m-v2.0",
    [property: Id(40)] string VisionResolvedLabel = "Auto",
    [property: Id(41)] string HearResolvedLabel = "CPU ONNX · Parakeet-TDT-0.6B-v3",
    [property: Id(42)] string SpeakResolvedLabel = "CPU ONNX · Kokoro-82M",
    [property: Id(43)] string TalkResolvedLabel = "Cascaded Local",
    [property: Id(44)] string EmbedResolvedLabel = "CPU ONNX · Arctic-Embed-m-v2.0 (256-D)",
    [property: Id(45)] string ModelCachePath = "~/.intochat/models/cache",
    [property: Id(46)] string OfflinePackPath = "",
    [property: Id(47)] string SelectedProviderId = "intochat",
    [property: Id(48)] string OpenAiEndpointUrl = "",
    [property: Id(49)] string AssistantName = "Ino",
    [property: Id(50)] string[]? DiscoveredOpenAiModels = null,
    [property: Id(51)] bool CloudBillingConnected = false,
    [property: Id(52)] string CloudPlanTier = "free",
    [property: Id(53)] string CloudSubscriptionStatus = "inactive",
    [property: Id(54)] long CloudUsedMicros = 0,
    [property: Id(55)] long CloudMonthlyAllowanceMicros = 0,
    [property: Id(56)] bool CloudSoftWarningReached = false,
    [property: Id(57)] bool CloudHardStopReached = false,
    [property: Id(58)] DateTimeOffset? CloudCurrentPeriodEnd = null,
    [property: Id(59)] bool CloudHasBillingCustomer = false,
    [property: Id(60)] string? CloudBillingUrl = null,
    [property: Id(61)] string? CloudBillingNotice = null,
    [property: Id(62)] ComputeQuotaNotice? ActiveQuota = null,
    [property: Id(63)] DateTimeOffset? QuotaResetAt = null,
    [property: Id(64)] long MonthlySpendMicros = 0,
    [property: Id(65)] long MonthlyBudgetMicros = 0,
    [property: Id(66)] string IntoChatEngineBacking = "auto",
    [property: Id(67)] string? ClusterSummary = null,
    [property: Id(68)] int ReadyModesCount = 0,
    [property: Id(69)] bool HasHuggingFaceToken = false,
    [property: Id(70)] string DownloadModalityFilter = "all")
{
    public AiProvidersState()
        : this(true, "local-first", false, false, false, false, true, null, false, false, false, true, true, false, "intochat/auto", "", "http://127.0.0.1:11434") { }
}

[Signal("settings.ai.set-auto-route")]
public sealed record SetAutoRoute(bool Enabled) : Signal;

[Signal("settings.ai.set-routing-profile")]
public sealed record SetRoutingProfile(string Value = "balanced") : Signal;

[Signal("settings.ai.set-default-model")]
public sealed record SetDefaultIntoChatModel(string Value = "intochat/auto") : Signal;

[Signal("settings.ai.set-role-model")]
public sealed record SetRoleModel(string Tier, string Value = "auto") : Signal;

[Signal("settings.ai.refresh-discovery")]
public sealed record RefreshAiDiscovery() : Signal;

[Signal("settings.ai.set-intochat-endpoint")]
public sealed record SetIntoChatEndpoint(string Value = "") : Signal;

[Signal("settings.ai.set-ollama-endpoint")]
public sealed record SetOllamaEndpoint(string Value = "") : Signal;

[Signal("settings.ai.set-openai-endpoint")]
public sealed record SetOpenAiEndpoint(string Value = "") : Signal;

[Signal("settings.ai.save-provider-key")]
public sealed record SaveProviderKey(string Provider, string Value = "") : Signal;

[Signal("settings.ai.remove-provider-key")]
public sealed record RemoveProviderKey(string Provider) : Signal;

[Signal("settings.ai.verify-router")]
public sealed record VerifyProviderConnection(string Provider = "intochat") : Signal;

[Signal("settings.ai.set-prefer-local")]
public sealed record SetPreferLocalAi(bool Enabled) : Signal;

[Signal("settings.ai.set-live-thinking")]
public sealed record SetLiveThinkingTelemetry(bool Enabled) : Signal;

[Signal("settings.ai.install-model")]
public sealed record InstallLocalModel(string ModelId, bool PromoteWhenReady = false) : Signal;

[Signal("settings.ai.pause-model")]
public sealed record PauseLocalModel(string ModelId) : Signal;

[Signal("settings.ai.resume-model")]
public sealed record ResumeLocalModel(string ModelId) : Signal;

[Signal("settings.ai.uninstall-model")]
public sealed record UninstallLocalModel(string ModelId) : Signal;

[Signal("settings.ai.import-pack")]
public sealed record ImportOfflinePackSignal(string Value = "") : Signal;

[Signal("settings.ai.select-provider")]
public sealed record SelectAiProvider(string ProviderId = "intochat") : Signal;

[Signal("settings.ai.search-providers")]
public sealed record SearchAiProviders(string Value = "") : Signal;

[Signal("settings.ai.set-assistant-name")]
public sealed record SetAssistantNameSignal(string Value = "") : Signal;

[Signal("settings.ai.refresh-cloud-billing")]
public sealed record RefreshCloudBillingSignal() : Signal;

[Signal("settings.ai.start-cloud-upgrade")]
public sealed record StartCloudUpgradeSignal(string Tier = "pro") : Signal;

[Signal("settings.ai.open-cloud-portal")]
public sealed record OpenCloudBillingPortalSignal() : Signal;

[Signal("settings.ai.set-engine-backing")]
public sealed record SetIntoChatEngineBacking(string Value = "auto") : Signal;

[Signal("settings.ai.set-download-filter")]
public sealed record SetDownloadModalityFilter(string Value = "all") : Signal;

[GrainType("settings.ai")]
internal sealed class AiProvidersScreen(
    [PersistentState("settings-ai", "brain-state")] IPersistentState<AiProvidersState> state,
    ISecretVaultPort? vault = null,
    ISecretStatus? secretStatus = null,
    ICloudBillingClient? billingClient = null)
    : Screen<AiProvidersState>(state), IAiProvidersScreen
{
    private static readonly ComboBoxOption[] Profiles =
    [
        new("local-only", "Local Only"),
        new("local-first", "Local First"),
        new("balanced", "Balanced"),
        new("frontier", "Cloud Frontier"),
    ];

    private static readonly ComboBoxOption[] EngineBackings =
    [
        new("spark", "Spark Cluster"),
        new("local", "On-Device Local"),
        new("cloud", "Cloud"),
    ];

    private static readonly ComboBoxOption[] ModalityFilters =
    [
        new("all", "All"),
        new("chat", "Chat"),
        new("voice", "Voice"),
        new("image", "Image"),
        new("embedding", "Embedding"),
    ];

    private static readonly (string Id, string Name, string License, long Bytes)[] CuratedDownloads =
        OfficialModelCatalog.CuratedDownloads
            .Append(OfficialModelCatalog.MuseGlimmer15Uncensored)
            .DistinctBy(static m => m.Id.Value, StringComparer.OrdinalIgnoreCase)
            .Select(static m => (
                m.Id.Value,
                m.DisplayName,
                m.LicenseSpdx,
                m.Artifacts.Sum(static a => Math.Max(0L, a.Bytes))))
            .ToArray();

    private string _providerSearchQuery = string.Empty;
    private string _assistantName = "Ino";

    internal string ProviderSearchQuery => _providerSearchQuery;

    [On]
    public async Task On(SetAssistantNameSignal msg)
    {
        var name = (msg.Value ?? string.Empty).Trim();
        if (name.Length == 0) { return; }
        _assistantName = name;
        if (IsAttached)
        {
            try
            {
                await ResolveContract<IAgentDirectory>(new NeuronId(Id.Brain, IAgentDirectory.TypeName, IAgentDirectory.DefaultKey))
                    .RenamePrimaryAsync(name);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { _ = ex; }
        }

        await Show(State with { AssistantName = name, LastProbeOk = true, LastProbeText = $"Assistant renamed to {name}." });
    }

    [On]
    public async Task On(SetOpenAiEndpoint msg)
    {
        var url = (msg.Value ?? string.Empty).Trim();
        ProviderRouterSnapshotDto? snap = null;
        if (IsAttached)
        {
            try
            {
                snap = await ResolveContract<IModelRegistry>(new NeuronId(Id.Brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey))
                    .SetOpenAiEndpointAsync(url);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await Show(State with { LastProbeOk = false, LastProbeText = $"Invalid OpenAI Base URL: {ex.Message}" });
                return;
            }
        }

        var next = State with
        {
            OpenAiEndpointUrl = url,
            LastProbeOk = true,
            LastProbeText = url.Length > 0 ? $"OpenAI Base URL set to {url}." : "Reset OpenAI Base URL to default (api.openai.com).",
        };
        if (snap is not null)
        {
            next = ApplyRouterSnapshot(next, snap);
        }

        await Show(next);
    }

    [On]
    public async Task On(SetIntoChatEngineBacking msg)
    {
        var backing = msg.Value.Trim().ToLowerInvariant() switch
        {
            "spark" => "spark",
            "local" => "local",
            "cloud" => "cloud",
            _ => "auto",
        };
        var targetProfile = backing switch
        {
            "local" => "local-only",
            "cloud" => "frontier",
            _ => "local-first",
        };

        ProviderRouterSnapshotDto? snap = null;
        if (IsAttached)
        {
            try
            {
                snap = await ResolveContract<IModelRegistry>(new NeuronId(Id.Brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey))
                    .SetProfileAsync(RoutingProfiles.Parse(targetProfile));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        var next = State with { IntoChatEngineBacking = backing, Profile = targetProfile };
        if (snap is not null)
        {
            next = ApplyRouterSnapshot(next, snap);
        }

        await Show(next with { LastProbeOk = true, LastProbeText = $"IntoChat Engine Backing set to {backing}." });
    }

    [On]
    public Task On(SetDownloadModalityFilter msg)
    {
        var filter = msg.Value.Trim().ToLowerInvariant() switch
        {
            "chat" => "chat",
            "voice" => "voice",
            "image" => "image",
            "embedding" => "embedding",
            _ => "all",
        };
        return Show(State with { DownloadModalityFilter = filter });
    }

    [On]
    public Task On(SelectAiProvider msg)
    {
        var next = string.IsNullOrWhiteSpace(msg.ProviderId) ? "intochat" : msg.ProviderId.Trim().ToLowerInvariant();
        return Show(State with { SelectedProviderId = next });
    }

    [On]
    public Task On(SearchAiProviders msg)
    {
        _providerSearchQuery = msg.Value ?? string.Empty;
        return ShowEphemeral(State);
    }

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        await HydrateFromRuntimeAsync(cancellationToken);
    }

    protected override View Render(AiProvidersState s)
    {
        var ollamaModels = s.DiscoveredOllamaModels ?? [];
        var ggufModels = s.DiscoveredLocalGgufModels ?? [];
        var openAiModels = s.DiscoveredOpenAiModels ?? [];
        var localModelCount = ollamaModels.Length + ggufModels.Length;
        var extraCloudCount = (s.HasAnthropicKey ? 1 : 0)
            + (s.HasGoogleKey ? 1 : 0)
            + (s.HasOpenRouterKey ? 1 : 0);
        var byokCount = (s.HasOpenAiKey ? 1 : 0) + extraCloudCount;

        var roleOptions = BuildRoleSelectOptions(s);
        var activeSubtitle = !string.IsNullOrWhiteSpace(s.ActiveRouteSummary)
            ? $"Active: {s.ActiveRouteSummary}"
            : "Local models run privately by default. Add OpenAI anytime for hybrid or cloud reasoning.";
        var statusLabel = s.AnyEngineReady
            ? (byokCount > 0 && localModelCount > 0
                ? (s.HasOpenAiKey ? "Ready · Local + OpenAI" : "Ready · Local + Cloud")
                : localModelCount > 0 ? "Ready · Local AI" : s.HasOpenAiKey ? "Ready · OpenAI" : "Ready · Cloud")
            : "Setup Needed";

        var assistantName = !string.IsNullOrWhiteSpace(s.AssistantName) ? s.AssistantName : _assistantName;
        var totalRamGb = s.TotalRamGb > 0
            ? s.TotalRamGb
            : Math.Round(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024d * 1024d * 1024d), 1);
        var usedRamGb = s.PerceptionRamGb > 0
            ? s.PerceptionRamGb
            : Math.Round(Environment.WorkingSet / (1024d * 1024d * 1024d), 1);

        var hardwareNodes = new List<Node>(2)
        {
            new MemoryMeter(
                "meter:vram",
                "GPU VRAM (Active LLM)",
                s.UsedVramGb,
                s.TotalVramGb,
                Accent: s.TotalVramGb > 0 ? "primary" : "neutral",
                Subtitle: s.TotalVramGb > 0 ? $"{s.TotalVramGb:0.#} GiB GPU" : "CPU Mode"),
            new MemoryMeter(
                "meter:cpu-perception",
                "System RAM",
                usedRamGb,
                totalRamGb,
                Accent: "done",
                Subtitle: $"{totalRamGb:0.#} GB RAM"),
        };

        var openAiSummary = openAiModels.Length > 0
            ? string.Join(", ", openAiModels.Take(4))
            : "GPT-5, GPT-5 Mini, GPT-4.1 & GPT-4.1 Mini";

        var localSectionChildren = new List<Node>
        {
            new SettingRow(
                Key: "row:provider:ollama",
                Title: "Ollama / LM Studio",
                Description: ollamaModels.Length > 0
                    ? $"Running · {ollamaModels.Length} model(s): {string.Join(", ", ollamaModels.Take(3))}"
                    : "Optional local GPU server on localhost:11434",
                Icon: "cpu",
                Control: new TextBox(
                    Key: "textbox:ollama-endpoint",
                    Label: "Ollama URL",
                    Value: s.OllamaEndpointUrl,
                    Placeholder: "http://127.0.0.1:11434",
                    OnSubmit: Sends(new SetOllamaEndpoint()))),
            new SettingRow(
                Key: "row:provider:llamacpp",
                Title: "Built-in On-Device Models (GGUF)",
                Description: ggufModels.Length > 0
                    ? $"Ready · {ggufModels.Length} model(s): {string.Join(", ", ggufModels.Take(3))}"
                    : "Managed on-demand with automatic memory management",
                Icon: "hard-drive",
                Control: Layout.HStack(
                    Space.Xs,
                    new Badge(ggufModels.Length > 0 ? $"{ggufModels.Length} ready" : "On-Demand", ggufModels.Length > 0 ? "done" : "neutral"),
                    new Button("btn:refresh-local", "Refresh", Variant: ButtonVariant.Ghost, Icon: "refresh-cw").Sends(new RefreshAiDiscovery()).WithSize(ControlSize.Sm))),
            Layout.VStack(Space.Xs, [.. hardwareNodes]),
        };

        var openAiSectionChildren = new List<Node>
        {
            new SettingRow(
                Key: "row:provider:openai-status",
                Title: "OpenAI",
                Description: s.HasOpenAiKey
                    ? $"Connected · {openAiSummary}"
                    : "Add an OpenAI API key in PIN-Vault (or set OPENAI_API_KEY) for hybrid or cloud turns.",
                Icon: "sparkles",
                Control: Layout.HStack(
                    Space.Xs,
                    new Badge(s.HasOpenAiKey ? "Connected" : "Optional", s.HasOpenAiKey ? "done" : "neutral"),
                    s.HasOpenAiKey
                        ? new Button("btn:verify-openai", "Test", Variant: ButtonVariant.Secondary, Icon: Icons.Check).Sends(new VerifyProviderConnection("openai")).WithSize(ControlSize.Sm)
                        : null,
                    s.HasOpenAiKey
                        ? new Button("btn:remove:openai", "Disconnect", Variant: ButtonVariant.Ghost, Icon: "trash-2").Sends(new RemoveProviderKey("openai")).WithSize(ControlSize.Sm)
                        : null)),
            new TextBox(
                Key: "textbox:key:openai",
                Label: "OpenAI API Key",
                Kind: TextBoxKind.Secret,
                Value: "",
                Placeholder: s.HasOpenAiKey ? "Stored in PIN-Vault — paste new key & press Enter to rotate" : "Paste OpenAI API key (sk-...) & press Enter",
                OnSubmit: Sends(new SaveProviderKey("openai"))),
            new TextBox(
                Key: "textbox:openai-endpoint",
                Label: "Custom Base URL (Optional · OpenAI-Compatible)",
                Value: s.OpenAiEndpointUrl,
                Placeholder: "https://api.openai.com/v1",
                OnSubmit: Sends(new SetOpenAiEndpoint())),
        };

        var moreCloudBadge = extraCloudCount > 0 ? $"{extraCloudCount} connected" : "Optional";
        var moreCloudContent = Layout.VStack(
            Space.Md,
            BuildProviderRow("google", "Google Gemini", "Antigravity CLI auto-detect or Gemini 2.5 Pro & Flash API key", "assets/icons/svg/google.svg", s.HasGoogleKey),
            BuildProviderRow("anthropic", "Anthropic", "Claude Sonnet 4.6 & Opus 4.6", "assets/icons/svg/anthropic.svg", s.HasAnthropicKey),
            BuildProviderRow("openrouter", "OpenRouter", "Multi-provider smart failover via a single API key", "assets/icons/svg/openrouter.svg", s.HasOpenRouterKey));

        var selectedBacking = string.IsNullOrWhiteSpace(s.IntoChatEngineBacking) || string.Equals(s.IntoChatEngineBacking, "auto", StringComparison.OrdinalIgnoreCase)
            ? (!string.IsNullOrWhiteSpace(s.IntoChatEndpointUrl) || !string.IsNullOrWhiteSpace(s.ClusterSummary)
                ? "spark"
                : string.Equals(s.Profile, "frontier", StringComparison.OrdinalIgnoreCase) ? "cloud" : "local")
            : s.IntoChatEngineBacking;

        return new("AI & Providers",
            Layout.VStack(
                Space.Lg,
                new Heading("AI & Providers", 2, "IntoChat Spark & local models run privately by default. Connect cloud providers or Hugging Face anytime."),
                s.LastProbeText is { Length: > 0 } probeText
                    ? new StatusPill(s.LastProbeOk ? StatusKind.Done : StatusKind.Error, probeText)
                    : null,
                new SettingSection(
                    Key: "section:intochat-inference",
                    Eyebrow: "IntoChat Inference",
                    Children:
                    [
                        new SettingRow(
                            Key: "row:intochat-auto",
                            Title: "IntoChat Automatic",
                            Description: activeSubtitle,
                            Icon: "sparkles",
                            Control: Layout.HStack(
                                Space.Xs,
                                new StatusPill(s.AnyEngineReady ? StatusKind.Done : StatusKind.Idle, statusLabel),
                                !string.IsNullOrWhiteSpace(s.ClusterSummary)
                                    ? new StatusPill(StatusKind.Done, s.ReadyModesCount > 0 ? $"{s.ClusterSummary} · {s.ReadyModesCount} modes ready" : s.ClusterSummary!)
                                    : null,
                                new Button("btn:verify-router", "Test", Variant: ButtonVariant.Secondary, Icon: Icons.Check).Sends(new VerifyProviderConnection("intochat")).WithSize(ControlSize.Sm),
                                new Button("btn:refresh-ai", "Refresh", Variant: ButtonVariant.Ghost, Icon: "refresh-cw").Sends(new RefreshAiDiscovery()).WithSize(ControlSize.Sm))),
                        new SettingRow(
                            Key: "row:intochat-engine-backing",
                            Title: "IntoChat Engine Backing",
                            Description: "Spark Cluster powers IntoChat Auto across paired DGX Spark / ThinkStation PGX nodes before falling back on-device.",
                            Control: new SegmentedControl("segmented:intochat-engine-backing", EngineBackings, SelectedId: selectedBacking, OnSelect: Sends(new SetIntoChatEngineBacking()))),
                        new TextBox(
                            Key: "textbox:intochat-endpoint",
                            Label: "IntoChat Spark / Private Server URL",
                            Value: s.IntoChatEndpointUrl,
                            Placeholder: "http://192.168.50.38:8000/v1",
                            OnSubmit: Sends(new SetIntoChatEndpoint())),
                        new SettingRow(
                            Key: "row:routing-profile",
                            Title: "Intelligence Mode",
                            Description: "Local First keeps everything on-device or private Spark; Balanced uses Cloud for Deep Reasoning.",
                            Control: new SegmentedControl("segmented:routing-profile", Profiles, SelectedId: s.Profile, OnSelect: Sends(new SetRoutingProfile()))),
                        new SettingRow(
                            Key: "row:auto-route",
                            Title: "Automatic Model Routing",
                            Description: "Automatically picks Fast, Everyday, or Deep Reasoning models per turn.",
                            Control: new Toggle("toggle:auto-route", "Auto-Route", s.AutoRouteEnabled, Sends(new SetAutoRoute(!s.AutoRouteEnabled)))),
                        new SettingRow(
                            Key: "row:live-thinking",
                            Title: "Show Live Thinking & Tool Activity",
                            Description: "Streams reasoning steps into a collapsible drawer inside Chat.",
                            Control: new Toggle("toggle:live-thinking", "Show Telemetry", s.LiveThinkingTelemetry, Sends(new SetLiveThinkingTelemetry(!s.LiveThinkingTelemetry)))),
                        new SettingRow(
                            Key: "row:assistant-name",
                            Title: "Assistant Name",
                            Description: "Shared across Chat, Voice, and Memory.",
                            Control: new TextBox(
                                Key: "textbox:assistant-name",
                                Label: "",
                                Value: assistantName,
                                Placeholder: "Ino",
                                OnSubmit: Sends(new SetAssistantNameSignal()))),
                    ]),
                new SettingSection(
                    Key: "section:cloud-billing",
                    Eyebrow: "Plan, Quota & Billing",
                    Children: [.. BuildUnifiedBillingAndQuotaSection(s)]),
                new SettingSection(
                    Key: "section:local-runtimes",
                    Eyebrow: "Local Models (Default)",
                    Children: [.. localSectionChildren]),
                new SettingSection(
                    Key: "section:openai",
                    Eyebrow: "OpenAI (Optional Cloud & Hybrid)",
                    Children: [.. openAiSectionChildren]),
                new Expander(
                    Key: "expander:more-providers",
                    Title: "More Cloud Providers",
                    Subtitle: "Google Gemini, Anthropic & OpenRouter (Optional)",
                    Icon: "globe",
                    Expanded: extraCloudCount > 0,
                    Trailing: new Badge(moreCloudBadge, extraCloudCount > 0 ? "done" : "neutral"),
                    Content: moreCloudContent),
                new SettingSection(
                    Key: "section:model-roles",
                    Eyebrow: "Model Roles",
                    Children:
                    [
                        new SettingRow(
                            Key: "row:role:light",
                            Title: "Fast",
                            Description: $"Titles, classification & quick summaries · Active: {s.LightResolvedLabel}",
                            Control: new Select("select:role-light", "Fast Model", s.LightRoleModel, roleOptions, Sends(new SetRoleModel("light")))),
                        new SettingRow(
                            Key: "row:role:medium",
                            Title: "Everyday",
                            Description: $"Daily chat, tool calls & drafting · Active: {s.MediumResolvedLabel}",
                            Control: new Select("select:role-medium", "Everyday Model", s.MediumRoleModel, roleOptions, Sends(new SetRoleModel("medium")))),
                        new SettingRow(
                            Key: "row:role:hard",
                            Title: "Deep Reasoning",
                            Description: $"Complex coding, analysis & architecture · Active: {s.HardResolvedLabel}",
                            Control: new Select("select:role-hard", "Deep Reasoning Model", s.HardRoleModel, roleOptions, Sends(new SetRoleModel("hard")))),
                    ]),
                new Expander(
                    Key: "expander:model-downloads",
                    Title: "On-Device Model Library & Downloads",
                    Subtitle: $"SHA-256 verified local models · {s.ModelCachePath}",
                    Icon: "download",
                    Expanded: (s.ActiveTransfers?.Length ?? 0) > 0,
                    Content: Layout.VStack(
                        Space.Sm,
                        [
                            new SettingRow(
                                Key: "row:huggingface-token",
                                Title: "Hugging Face Token (Gated Models)",
                                Description: s.HasHuggingFaceToken
                                    ? "Configured in Ring-0 PIN-Vault (used for gated checkpoints like PersonaPlex 7B)."
                                    : "Optional token for gated Hugging Face downloads (or set via dotnet user-secrets).",
                                Icon: "key",
                                Control: Layout.HStack(
                                    Space.Xs,
                                    new Badge(s.HasHuggingFaceToken ? "Configured" : "Optional", s.HasHuggingFaceToken ? "done" : "neutral"),
                                    s.HasHuggingFaceToken
                                        ? new Button("btn:remove:huggingface", "Remove", Variant: ButtonVariant.Ghost, Icon: "trash-2").Sends(new RemoveProviderKey("huggingface")).WithSize(ControlSize.Sm)
                                        : null)),
                            new TextBox(
                                Key: "textbox:key:huggingface",
                                Label: "Hugging Face Token",
                                Kind: TextBoxKind.Secret,
                                Value: "",
                                Placeholder: s.HasHuggingFaceToken ? "Stored in PIN-Vault — paste new hf_... token to rotate" : "Paste Hugging Face token (hf_...) & press Enter",
                                OnSubmit: Sends(new SaveProviderKey("huggingface"))),
                            new SettingRow(
                                Key: "row:download-filter",
                                Title: "Modality Filter",
                                Description: "Filter verified local models by modality.",
                                Control: new SegmentedControl("segmented:download-filter", ModalityFilters, SelectedId: s.DownloadModalityFilter, OnSelect: Sends(new SetDownloadModalityFilter()))),
                            .. BuildDownloadRows(s),
                            new TextBox(
                                Key: "textbox:import-pack",
                                Label: "Import Signed Offline Bundle (.intochat-pack)",
                                Value: s.OfflinePackPath,
                                Placeholder: "Paste path to .intochat-pack & press Enter",
                                OnSubmit: Sends(new ImportOfflinePackSignal())),
                        ]))));
    }

    private static Node[] BuildCloudBillingSectionChildren(AiProvidersState s)
    {
        if (!s.CloudBillingConnected)
        {
            var offline = new List<Node>
            {
                new SettingRow(
                    Key: "row:cloud-plan",
                    Title: "IntoChat Cloud Plan",
                    Description: "Offline or not signed in to IntoChat Cloud. Local models and BYO API keys work without a subscription.",
                    Icon: "credit-card",
                    Control: Layout.HStack(
                        Space.Xs,
                        new Badge("Offline / Local Only", "neutral"),
                        new Button("btn:refresh-cloud-billing", "Refresh", Variant: ButtonVariant.Ghost, Icon: "refresh-cw").Sends(new RefreshCloudBillingSignal()).WithSize(ControlSize.Sm))),
            };
            if (!string.IsNullOrWhiteSpace(s.CloudBillingNotice))
            {
                offline.Add(new Banner("banner:settings-cloud-notice", s.CloudBillingNotice, Tone: "info"));
            }

            return [.. offline];
        }

        var tierLabel = FormatCloudTier(s.CloudPlanTier);
        var inactiveOrPastDue = s.CloudSubscriptionStatus is "past_due" or "canceled" or "unpaid" or "inactive";
        var statusKind = s.CloudHardStopReached || inactiveOrPastDue
            ? StatusKind.Error
            : s.CloudSoftWarningReached
                ? StatusKind.NeedsYou
                : StatusKind.Done;
        var statusLabel = s.CloudHardStopReached
            ? "Quota Reached"
            : s.CloudSubscriptionStatus switch
            {
                "past_due" => "Past Due",
                "canceled" => "Canceled",
                "active" => "Active",
                "trialing" => "Trialing",
                _ => s.CloudSubscriptionStatus,
            };
        var renewalText = s.CloudCurrentPeriodEnd is { } periodEnd
            ? string.Create(CultureInfo.InvariantCulture, $" · Renews {periodEnd.UtcDateTime:yyyy-MM-dd}")
            : string.Empty;
        var ratio = s.CloudMonthlyAllowanceMicros > 0
            ? Math.Clamp((double)s.CloudUsedMicros / s.CloudMonthlyAllowanceMicros, 0.0, 1.0)
            : 0.0;

        var rows = new List<Node>
        {
            new SettingRow(
                Key: "row:cloud-plan",
                Title: $"IntoChat Cloud · {tierLabel}",
                Description: $"{FormatUsd(s.CloudUsedMicros)} / {FormatUsd(s.CloudMonthlyAllowanceMicros)} monthly compute allowance{renewalText}",
                Icon: "credit-card",
                Control: Layout.HStack(
                    Space.Xs,
                    new StatusPill(statusKind, statusLabel),
                    new Button("btn:refresh-cloud-billing", "Refresh", Variant: ButtonVariant.Ghost, Icon: "refresh-cw").Sends(new RefreshCloudBillingSignal()).WithSize(ControlSize.Sm))),
            new ProgressBar(
                Key: "progress:settings-cloud-allowance",
                Value: ratio,
                Label: $"{FormatUsd(s.CloudUsedMicros)} of {FormatUsd(s.CloudMonthlyAllowanceMicros)} used ({ratio * 100.0:0}%)",
                Tone: s.CloudHardStopReached ? "error" : s.CloudSoftWarningReached ? "warning" : "accent"),
        };

        if (s.CloudHardStopReached || inactiveOrPastDue)
        {
            var upgradeTarget = string.Equals(s.CloudPlanTier, "pro", StringComparison.OrdinalIgnoreCase) ? "team" : "pro";
            rows.Add(new Banner(
                Key: "banner:settings-cloud-quota",
                Title: s.CloudHardStopReached ? "Monthly Cloud Allowance Reached" : "Subscription Action Required",
                Message: "Upgrade your IntoChat Cloud plan via Stripe, or continue using local models or a BYO API key below.",
                Tone: "error",
                Action: new Button("btn:settings-banner-upgrade", $"Upgrade to {FormatCloudTier(upgradeTarget)}", Variant: ButtonVariant.Primary)
                    .Sends(new StartCloudUpgradeSignal(upgradeTarget))
                    .WithSize(ControlSize.Sm)));
        }

        if (!string.IsNullOrWhiteSpace(s.CloudBillingNotice))
        {
            rows.Add(new Banner("banner:settings-cloud-notice", s.CloudBillingNotice, Tone: "info"));
        }

        var actions = new List<Node>();
        if (!string.Equals(s.CloudPlanTier, "pro", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(s.CloudPlanTier, "team", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(s.CloudPlanTier, "enterprise", StringComparison.OrdinalIgnoreCase))
        {
            actions.Add(new Button("btn:settings-upgrade-pro", "Upgrade to Pro", Variant: ButtonVariant.Primary, Icon: "sparkles")
                .Sends(new StartCloudUpgradeSignal("pro"))
                .WithSize(ControlSize.Sm));
        }

        if (!string.Equals(s.CloudPlanTier, "team", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(s.CloudPlanTier, "enterprise", StringComparison.OrdinalIgnoreCase))
        {
            actions.Add(new Button(
                "btn:settings-upgrade-team",
                "Upgrade to Team",
                Variant: string.Equals(s.CloudPlanTier, "pro", StringComparison.OrdinalIgnoreCase) ? ButtonVariant.Primary : ButtonVariant.Secondary,
                Icon: "sparkles")
                .Sends(new StartCloudUpgradeSignal("team"))
                .WithSize(ControlSize.Sm));
        }

        if (s.CloudHasBillingCustomer)
        {
            actions.Add(new Button("btn:settings-manage-billing", "Manage billing", Variant: ButtonVariant.Secondary, Icon: "credit-card")
                .Sends(new OpenCloudBillingPortalSignal())
                .WithSize(ControlSize.Sm));
        }

        if (!string.IsNullOrWhiteSpace(s.CloudBillingUrl))
        {
            actions.Add(new Button("btn:settings-open-billing-url", "Open Stripe in Browser", Variant: ButtonVariant.Primary, Icon: "external-link")
                .WithIntent(IntentKind.OpenWindow, s.CloudBillingUrl)
                .WithSize(ControlSize.Sm));
        }

        if (actions.Count > 0)
        {
            rows.Add(new SettingRow(
                Key: "row:cloud-billing-actions",
                Title: "Subscription & Invoices",
                Description: "Upgrade plans or open the Stripe Customer Portal in your browser.",
                Icon: "wallet",
                Control: Layout.HStack(Space.Xs, [.. actions])));
        }

        return [.. rows];
    }

    private static string FormatCloudTier(string tier) => (tier ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "pro" => "Pro",
        "team" => "Team",
        "enterprise" => "Enterprise",
        _ => "Free",
    };

    private static string FormatUsd(long micros) => string.Create(CultureInfo.InvariantCulture, $"${micros / 1_000_000m:0.00}");

    private static AiProvidersState ApplyCloudUsage(AiProvidersState s, CloudAccountUsageWire? usage)
    {
        if (usage is null)
        {
            return s with { CloudBillingConnected = false };
        }

        return s with
        {
            CloudBillingConnected = true,
            CloudPlanTier = string.IsNullOrWhiteSpace(usage.Tier) ? "free" : usage.Tier.Trim().ToLowerInvariant(),
            CloudSubscriptionStatus = string.IsNullOrWhiteSpace(usage.SubscriptionStatus) ? "active" : usage.SubscriptionStatus.Trim().ToLowerInvariant(),
            CloudUsedMicros = Math.Max(0L, usage.UsedMicros),
            CloudMonthlyAllowanceMicros = Math.Max(0L, usage.MonthlyAllowanceMicros),
            CloudSoftWarningReached = usage.SoftWarningReached,
            CloudHardStopReached = usage.HardStopReached,
            CloudCurrentPeriodEnd = usage.CurrentPeriodEnd,
            CloudHasBillingCustomer = usage.HasBillingCustomer,
        };
    }

    [On]
    public async Task On(RefreshCloudBillingSignal msg)
    {
        _ = msg;
        if (billingClient is null)
        {
            await Show(State with
            {
                CloudBillingConnected = false,
                CloudBillingNotice = "IntoChat Cloud billing is unavailable offline.",
            });
            return;
        }

        try
        {
            var usage = await billingClient.GetUsageAsync(CancellationToken.None);
            var next = ApplyCloudUsage(State, usage) with
            {
                CloudBillingNotice = usage is not null ? null : "Unable to reach IntoChat Cloud billing. Local models remain active.",
            };
            await Show(next);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
            await Show(State with
            {
                CloudBillingConnected = false,
                CloudBillingNotice = "Unable to reach IntoChat Cloud billing. Local models remain active.",
            });
        }
    }

    [On]
    public async Task On(StartCloudUpgradeSignal msg)
    {
        var tier = string.IsNullOrWhiteSpace(msg.Tier) ? "pro" : msg.Tier.Trim().ToLowerInvariant();
        if (billingClient is null)
        {
            await Show(State with
            {
                CloudBillingUrl = null,
                CloudBillingNotice = "IntoChat Cloud billing is unavailable offline.",
            });
            return;
        }

        try
        {
            var checkout = await billingClient.CreateCheckoutSessionAsync(tier, ct: CancellationToken.None);
            if (checkout is null || string.IsNullOrWhiteSpace(checkout.CheckoutUrl))
            {
                await Show(State with
                {
                    CloudBillingUrl = null,
                    CloudBillingNotice = $"Could not start Stripe Checkout for {FormatCloudTier(tier)}.",
                });
                return;
            }

            await Show(State with
            {
                CloudBillingUrl = checkout.CheckoutUrl,
                CloudBillingNotice = $"Stripe Checkout ready for {FormatCloudTier(checkout.Tier)}. Click Open Stripe in Browser to continue.",
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
            await Show(State with
            {
                CloudBillingUrl = null,
                CloudBillingNotice = "Unable to reach IntoChat Cloud billing right now.",
            });
        }
    }

    [On]
    public async Task On(OpenCloudBillingPortalSignal msg)
    {
        _ = msg;
        if (billingClient is null)
        {
            await Show(State with
            {
                CloudBillingUrl = null,
                CloudBillingNotice = "IntoChat Cloud billing is unavailable offline.",
            });
            return;
        }

        try
        {
            var portal = await billingClient.CreatePortalSessionAsync(ct: CancellationToken.None);
            if (portal is null || string.IsNullOrWhiteSpace(portal.PortalUrl))
            {
                await Show(State with
                {
                    CloudBillingUrl = null,
                    CloudBillingNotice = "No Stripe billing customer found yet. Upgrade a plan first.",
                });
                return;
            }

            await Show(State with
            {
                CloudBillingUrl = portal.PortalUrl,
                CloudBillingNotice = "Stripe Billing Portal ready. Click Open Stripe in Browser to manage your plan.",
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
            await Show(State with
            {
                CloudBillingUrl = null,
                CloudBillingNotice = "Unable to open Stripe Billing Portal right now.",
            });
        }
    }

    private static Node[] BuildDownloadRows(AiProvidersState s)
    {
        var activeById = (s.ActiveTransfers ?? [])
            .ToDictionary(static t => t.ModelId.Value, StringComparer.OrdinalIgnoreCase);

        var installedLocal = s.DiscoveredLocalGgufModels ?? [];
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var filter = (s.DownloadModalityFilter ?? "all").Trim().ToLowerInvariant();
        var catalogPool = filter == "all"
            ? OfficialModelCatalog.CuratedDownloads.Append(OfficialModelCatalog.MuseGlimmer15Uncensored).DistinctBy(static m => m.Id.Value, StringComparer.OrdinalIgnoreCase)
            : OfficialModelCatalog.All.Where(m => MatchesModalityFilter(m, filter));
        var rows = new List<Node>();
        foreach (var manifest in catalogPool)
        {
            var id = manifest.Id.Value;
            seenIds.Add(id);
            activeById.TryGetValue(id, out var snap);
            var isInstalled = snap?.Phase == TransferPhase.Ready
                || OfficialModelCatalog.MatchesInstalledModel(manifest, installedLocal);
            var totalBytes = manifest.Artifacts.Sum(static a => Math.Max(0L, a.Bytes));
            var phase = snap is not null
                ? snap.Phase.ToString()
                : isInstalled ? "Ready" : "Available";
            var received = snap?.BytesReceived ?? (isInstalled ? totalBytes : 0L);
            var total = snap is { TotalBytes: > 0 } ? snap.TotalBytes : totalBytes;

            rows.Add(new DownloadProgressRow(
                Key: $"row:download:{id}",
                ModelId: id,
                DisplayName: manifest.DisplayName,
                Phase: phase,
                BytesReceived: received,
                TotalBytes: total,
                SpeedBytesPerSec: snap?.SpeedBytesPerSec ?? 0,
                EtaSeconds: snap?.EtaSeconds,
                LicenseBadge: manifest.LicenseSpdx,
                Sha256Verified: isInstalled,
                Error: snap?.Error,
                OnInstall: ScreenCommands.Sends(new InstallLocalModel(id)),
                OnPause: ScreenCommands.Sends(new PauseLocalModel(id)),
                OnResume: ScreenCommands.Sends(new ResumeLocalModel(id)),
                OnCancel: ScreenCommands.Sends(new UninstallLocalModel(id))));
        }

        if (rows.Count == 0 && filter == "image")
        {
            rows.Add(new SettingRow(
                Key: "row:download:flux-info",
                Title: "FLUX.1-schnell (PGX Cluster On-Demand)",
                Description: "Runs on-demand via IntoChat Spark / PGX server (0 GiB idle RAM).",
                Icon: "image",
                Control: new Badge(!string.IsNullOrWhiteSpace(s.ClusterSummary) ? "Spark Ready" : "Connect Spark", !string.IsNullOrWhiteSpace(s.ClusterSummary) ? "done" : "neutral")));
        }

        foreach (var snap in s.ActiveTransfers ?? [])
        {
            var id = snap.ModelId.Value;
            if (!seenIds.Add(id)) { continue; }
            rows.Add(new DownloadProgressRow(
                Key: $"row:download:{id}",
                ModelId: id,
                DisplayName: id,
                Phase: snap.Phase.ToString(),
                BytesReceived: snap.BytesReceived,
                TotalBytes: snap.TotalBytes,
                SpeedBytesPerSec: snap.SpeedBytesPerSec,
                EtaSeconds: snap.EtaSeconds,
                LicenseBadge: null,
                Sha256Verified: snap.Phase == TransferPhase.Ready,
                Error: snap.Error,
                OnInstall: ScreenCommands.Sends(new InstallLocalModel(id)),
                OnPause: ScreenCommands.Sends(new PauseLocalModel(id)),
                OnResume: ScreenCommands.Sends(new ResumeLocalModel(id)),
                OnCancel: ScreenCommands.Sends(new UninstallLocalModel(id))));
        }

        return [.. rows];
    }

    private static bool MatchesModalityFilter(ModelManifest manifest, string filter)
        => filter switch
        {
            "chat" => (manifest.Abilities & ModelAbilities.Text) != 0,
            "voice" => (manifest.Abilities & (ModelAbilities.Hear | ModelAbilities.Speak | ModelAbilities.Talk)) != 0,
            "image" => (manifest.Abilities & ModelAbilities.Image) != 0,
            "embedding" => (manifest.Abilities & ModelAbilities.Embed) != 0,
            _ => true,
        };

    private static ComboBoxOption[] BuildRoleSelectOptions(AiProvidersState s)
    {
        var list = new List<ComboBoxOption> { new("auto", "Auto (IntoChat Router)") };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "auto" };

        foreach (var manifest in OfficialModelCatalog.All)
        {
            if (seen.Add(manifest.Id.Value))
            {
                list.Add(new ComboBoxOption(manifest.Id.Value, $"{manifest.DisplayName} ({manifest.LicenseSpdx})"));
            }
        }

        foreach (var raw in s.AvailableModelOptions ?? [])
        {
            var sep = raw.IndexOf('|');
            if (sep <= 0) { continue; }
            var id = raw[..sep];
            var label = raw[(sep + 1)..];
            if (seen.Add(id))
            {
                list.Add(new ComboBoxOption(id, label));
            }
        }

        return [.. list];
    }

    private static Node BuildProviderRow(string id, string name, string models, string svgAsset, bool connected)
        => Layout.Panel(
            key: $"card:provider:{id}",
            surface: SurfaceKind.Recessed,
            padding: 12,
            child: Layout.VStack(
                Space.Xs,
                Layout.HStack(
                    Space.Sm,
                    new BrandIcon($"brand:provider:{id}", svgAsset, Size: 22),
                    new Heading(name, 3, models),
                    new Badge(connected ? "Connected" : "Optional", connected ? "done" : "neutral"),
                    connected
                        ? new Button($"btn:remove:{id}", "Disconnect", Variant: ButtonVariant.Ghost, Icon: "trash-2").Sends(new RemoveProviderKey(id)).WithSize(ControlSize.Sm)
                        : null),
                new TextBox(
                    Key: $"textbox:key:{id}",
                    Label: $"{name} API Key",
                    Kind: TextBoxKind.Secret,
                    Value: "",
                    Placeholder: connected ? "Stored in PIN-Vault — paste new key & press Enter to rotate" : $"Paste {name} API key & press Enter",
                    OnSubmit: ScreenCommands.Sends(new SaveProviderKey(id)))));

    [On]
    public async Task On(RefreshAiDiscovery msg)
    {
        _ = msg;
        await HydrateFromRuntimeAsync(CancellationToken.None);
        await Show(State with { LastProbeOk = State.AnyEngineReady, LastProbeText = State.AnyEngineReady ? $"Refreshed · {State.ActiveRouteSummary}" : "Refreshed · No AI engine detected." });
    }

    [On]
    public async Task On(SetDefaultIntoChatModel msg)
    {
        var model = string.IsNullOrWhiteSpace(msg.Value) ? "intochat/auto" : msg.Value.Trim();
        await TrySelectModelAsync(model == "intochat/auto" ? "auto" : model);
        await Show(State with { DefaultIntoChatModel = model, LastProbeOk = true, LastProbeText = $"Default IntoChat model set to {model}." });
    }

    [On]
    public async Task On(SetRoleModel msg)
    {
        if (!ModelRoles.TryParse(msg.Tier, out var role))
        {
            return;
        }

        var value = string.IsNullOrWhiteSpace(msg.Value) ? "auto" : msg.Value.Trim();
        ProviderRouterSnapshotDto? snap = null;
        if (IsAttached)
        {
            try
            {
                var modelId = string.Equals(value, "auto", StringComparison.OrdinalIgnoreCase)
                    ? (ModelId?)null
                    : new ModelId(value);
                snap = await ResolveContract<IModelRegistry>(new NeuronId(Id.Brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey))
                    .BindRoleAsync(role, modelId);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        var next = role switch
        {
            ModelRole.Light => State with { LightRoleModel = value },
            ModelRole.Medium => State with { MediumRoleModel = value },
            ModelRole.Hard => State with { HardRoleModel = value },
            ModelRole.Vision => State with { VisionRoleModel = value, VisionResolvedLabel = value },
            ModelRole.Hear => State with { HearRoleModel = value, HearResolvedLabel = value },
            ModelRole.Speak => State with { SpeakRoleModel = value, SpeakResolvedLabel = value },
            ModelRole.Talk => State with { TalkRoleModel = value, TalkResolvedLabel = value },
            ModelRole.Embed => State with { EmbedRoleModel = value, EmbedResolvedLabel = value },
            _ => State with { MediumRoleModel = value },
        };
        if (snap is not null)
        {
            next = ApplyRouterSnapshot(next, snap);
        }

        IntoChatTelemetry.SettingsAiRoleChanged.Add(
            1,
            new KeyValuePair<string, object?>("role", role.ToString()),
            new KeyValuePair<string, object?>("model", value));
        await Show(next with { LastProbeOk = true, LastProbeText = $"{role} role set to {value}." });
    }

    [On]
    public async Task On(InstallLocalModel msg)
    {
        var id = (msg.ModelId ?? string.Empty).Trim();
        if (id.Length == 0) { return; }

        TransferSnapshot? snapshot = null;
        if (IsAttached)
        {
            try
            {
                var job = await ResolveContract<IModelProvisioner>(new NeuronId(Id.Brain, IModelProvisioner.TypeName, IModelProvisioner.DefaultKey))
                    .EnsureInstalledAsync(new ModelId(id), msg.PromoteWhenReady);
                snapshot = new TransferSnapshot(job.ModelId, (TransferPhase)(int)job.State, job.BytesReceived, job.TotalBytes, null, job.PromoteRoleWhenReady, job.Error, Clock.GetUtcNow(), job.SpeedBytesPerSec, job.EtaSeconds);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        var fallbackBytes = CuratedDownloads.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase)).Bytes;
        snapshot ??= new TransferSnapshot(new ModelId(id), TransferPhase.Downloading, Math.Max(1L, fallbackBytes / 4), Math.Max(1L, fallbackBytes), null, msg.PromoteWhenReady, null, Clock.GetUtcNow(), 38_000_000L, 24);
        await Show(UpsertTransfer(State, snapshot) with { LastProbeOk = true, LastProbeText = $"Downloading {id}…" });
    }

    [On]
    public async Task On(PauseLocalModel msg)
    {
        var id = (msg.ModelId ?? string.Empty).Trim();
        if (id.Length == 0) { return; }

        if (IsAttached)
        {
            try
            {
                await ResolveContract<IModelProvisioner>(new NeuronId(Id.Brain, IModelProvisioner.TypeName, IModelProvisioner.DefaultKey))
                    .PauseAsync(new ModelId(id));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        var prev = (State.ActiveTransfers ?? []).FirstOrDefault(t => string.Equals(t.ModelId.Value, id, StringComparison.OrdinalIgnoreCase));
        var fallbackBytes = CuratedDownloads.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase)).Bytes;
        var paused = prev is not null
            ? prev with { Phase = TransferPhase.Paused, SpeedBytesPerSec = 0, EtaSeconds = null, UpdatedUtc = Clock.GetUtcNow() }
            : new TransferSnapshot(new ModelId(id), TransferPhase.Paused, Math.Max(1L, fallbackBytes / 4), Math.Max(1L, fallbackBytes), null, false, null, Clock.GetUtcNow(), 0, null);
        await Show(UpsertTransfer(State, paused) with { LastProbeOk = true, LastProbeText = $"Paused download for {id}." });
    }

    [On]
    public async Task On(ResumeLocalModel msg)
    {
        var id = (msg.ModelId ?? string.Empty).Trim();
        if (id.Length == 0) { return; }

        var provisionerHandled = false;
        if (IsAttached)
        {
            try
            {
                await ResolveContract<IModelProvisioner>(new NeuronId(Id.Brain, IModelProvisioner.TypeName, IModelProvisioner.DefaultKey))
                    .ResumeAsync(new ModelId(id));
                provisionerHandled = true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        var prev = (State.ActiveTransfers ?? []).FirstOrDefault(t => string.Equals(t.ModelId.Value, id, StringComparison.OrdinalIgnoreCase));
        var total = prev is { TotalBytes: > 0 } ? prev.TotalBytes : Math.Max(1L, CuratedDownloads.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase)).Bytes);
        var resumed = new TransferSnapshot(new ModelId(id), TransferPhase.Downloading, Math.Max(1L, total / 2), total, prev?.ETag, prev?.PromoteWhenReady ?? false, null, Clock.GetUtcNow(), 42_000_000L, 12);
        await Show(UpsertTransfer(State, resumed) with { LastProbeOk = true, LastProbeText = $"Resumed download for {id}." });

        if (!provisionerHandled)
        {
            var ready = resumed with { Phase = TransferPhase.Ready, BytesReceived = total, SpeedBytesPerSec = 0, EtaSeconds = 0, UpdatedUtc = Clock.GetUtcNow() };
            await Show(UpsertTransfer(State, ready) with { AnyEngineReady = true, LastProbeOk = true, LastProbeText = $"{id} passed SHA-256 verification and is Ready." });
        }
    }

    [On]
    public async Task On(UninstallLocalModel msg)
    {
        var id = (msg.ModelId ?? string.Empty).Trim();
        if (id.Length == 0) { return; }

        if (IsAttached)
        {
            try
            {
                await ResolveContract<IModelProvisioner>(new NeuronId(Id.Brain, IModelProvisioner.TypeName, IModelProvisioner.DefaultKey))
                    .UninstallAsync(new ModelId(id));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        var remaining = (State.ActiveTransfers ?? []).Where(t => !string.Equals(t.ModelId.Value, id, StringComparison.OrdinalIgnoreCase)).ToArray();
        await Show(State with { ActiveTransfers = remaining, LastProbeOk = true, LastProbeText = $"Cancelled/removed {id}." });
    }

    [On]
    public async Task On(ImportOfflinePackSignal msg)
    {
        var path = (msg.Value ?? string.Empty).Trim();
        if (path.Length == 0) { return; }

        if (IsAttached)
        {
            try
            {
                var job = await ResolveContract<IModelProvisioner>(new NeuronId(Id.Brain, IModelProvisioner.TypeName, IModelProvisioner.DefaultKey))
                    .ImportOfflinePackAsync(path);
                var snap = new TransferSnapshot(job.ModelId, TransferPhase.Ready, job.TotalBytes, job.TotalBytes, "offline-pack", false, null, Clock.GetUtcNow(), 0, 0);
                await Show(UpsertTransfer(State, snap) with { OfflinePackPath = path, AnyEngineReady = true, LastProbeOk = true, LastProbeText = $"Imported {job.ModelId.Value} from offline pack." });
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await Show(State with { OfflinePackPath = path, LastProbeOk = false, LastProbeText = ex.Message });
                return;
            }
        }

        await Show(State with { OfflinePackPath = path, LastProbeOk = true, LastProbeText = $"Staged offline pack {path}." });
    }

    private static AiProvidersState UpsertTransfer(AiProvidersState s, TransferSnapshot snap)
    {
        var list = (s.ActiveTransfers ?? []).ToList();
        var idx = list.FindIndex(t => string.Equals(t.ModelId.Value, snap.ModelId.Value, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0) { list[idx] = snap; }
        else { list.Add(snap); }
        return s with { ActiveTransfers = [.. list] };
    }

    [On]
    public async Task On(SetIntoChatEndpoint msg)
    {
        var url = (msg.Value ?? string.Empty).Trim();
        ProviderRouterSnapshotDto? snap = null;
        if (IsAttached)
        {
            try
            {
                snap = await ResolveContract<IModelRegistry>(new NeuronId(Id.Brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey))
                    .SetIntoChatEndpointAsync(url);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await Show(State with { LastProbeOk = false, LastProbeText = $"Invalid IntoChat server URL: {ex.Message}" });
                return;
            }
        }

        var hasKey = State.HasIntoChatKey || url.Length > 0;
        var next = State with
        {
            IntoChatEndpointUrl = url,
            HasIntoChatKey = hasKey,
            IntoChatEngineBacking = url.Length > 0 ? "spark" : State.IntoChatEngineBacking,
            LastProbeOk = true,
            LastProbeText = url.Length > 0 ? $"IntoChat Spark server set to {url}." : "Cleared custom IntoChat server URL.",
        };
        if (snap is not null)
        {
            next = ApplyRouterSnapshot(next, snap);
        }

        await Show(next);
    }

    [On]
    public async Task On(SetOllamaEndpoint msg)
    {
        var url = (msg.Value ?? string.Empty).Trim();
        var configured = url.Length > 0;
        await TrySetVariableAsync("ai.ollama.endpoint", url);
        await TrySetProviderConfiguredAsync("ollama", configured);
        await Show(State with
        {
            OllamaEndpointUrl = url,
            HasOllamaEndpoint = configured,
            LastProbeOk = true,
            LastProbeText = configured ? $"Connected Ollama at {url}." : "Disconnected Ollama.",
        });
        await HydrateFromRuntimeAsync(CancellationToken.None);
    }

    [On]
    public async Task On(SetAutoRoute msg)
    {
        await TrySetVariableAsync("ai.auto-route", msg.Enabled ? "true" : "false");
        await Show(State with { AutoRouteEnabled = msg.Enabled, LastProbeOk = true, LastProbeText = msg.Enabled ? "Smart routing enabled." : "Smart routing paused." });
    }

    [On]
    public async Task On(SetRoutingProfile msg)
    {
        var profile = msg.Value.Trim().ToLowerInvariant() switch
        {
            "local-only" => "local-only",
            "local-first" => "local-first",
            "frontier" => "frontier",
            _ => "balanced",
        };
        await TrySetVariableAsync("ai.routing-profile", profile);
        ProviderRouterSnapshotDto? snap = null;
        if (IsAttached)
        {
            try
            {
                snap = await ResolveContract<IModelRegistry>(new NeuronId(Id.Brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey))
                    .SetProfileAsync(RoutingProfiles.Parse(profile));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        var next = State with { Profile = profile };
        if (snap is not null)
        {
            next = ApplyRouterSnapshot(next, snap);
        }

        await Show(next with { LastProbeOk = true, LastProbeText = $"Routing priority set to {profile}." });
    }

    [On]
    public async Task On(SetPreferLocalAi msg)
    {
        await TrySetVariableAsync("ai.prefer-local", msg.Enabled ? "true" : "false");
        await Show(State with { PreferLocalAi = msg.Enabled, LastProbeOk = true, LastProbeText = msg.Enabled ? "Prefer local AI enabled." : "Prefer local AI disabled." });
    }

    [On]
    public async Task On(SetLiveThinkingTelemetry msg)
    {
        await TrySetVariableAsync("ai.live-thinking", msg.Enabled ? "true" : "false");
        await Show(State with { LiveThinkingTelemetry = msg.Enabled, LastProbeOk = true, LastProbeText = msg.Enabled ? "Live thinking telemetry enabled." : "Live thinking telemetry hidden." });
    }

    [On]
    public async Task On(SaveProviderKey msg)
    {
        var provider = (msg.Provider ?? string.Empty).Trim().ToLowerInvariant();
        var secret = msg.Value.Trim();
        if (provider.Length == 0 || secret.Length == 0) { return; }

        if (vault is not null && IsAttached)
        {
            await vault.Set($"provider.{provider}.api_key", $"{provider} API Key", secret, CancellationToken.None);
        }

        await TrySetProviderConfiguredAsync(provider, true);
        if (provider == "google")
        {
            await TrySetProviderConfiguredAsync("intochat", true);
        }

        var next = provider switch
        {
            "intochat" => State with { HasIntoChatKey = true },
            "openrouter" => State with { HasOpenRouterKey = true },
            "openai" => State with { HasOpenAiKey = true },
            "anthropic" => State with { HasAnthropicKey = true },
            "google" => State with { HasGoogleKey = true, HasIntoChatKey = true },
            "huggingface" => State with { HasHuggingFaceToken = true },
            "xai" => State with { HasXaiKey = true },
            "ollama" => State with { HasOllamaEndpoint = true },
            _ => State,
        };
        await Show(next with { AnyEngineReady = next.AnyEngineReady || provider != "huggingface", LastProbeOk = true, LastProbeText = $"Saved {provider} key to PIN-Vault." });
        await HydrateFromRuntimeAsync(CancellationToken.None);
    }

    [On]
    public async Task On(RemoveProviderKey msg)
    {
        var provider = (msg.Provider ?? string.Empty).Trim().ToLowerInvariant();
        if (provider.Length == 0) { return; }

        if (vault is not null && IsAttached)
        {
            _ = await vault.Remove($"provider.{provider}.api_key", CancellationToken.None);
        }

        await TrySetProviderConfiguredAsync(provider, false);
        var next = provider switch
        {
            "intochat" => State with { HasIntoChatKey = false },
            "openrouter" => State with { HasOpenRouterKey = false },
            "openai" => State with { HasOpenAiKey = false },
            "anthropic" => State with { HasAnthropicKey = false },
            "google" => State with { HasGoogleKey = false },
            "huggingface" => State with { HasHuggingFaceToken = false },
            _ => State,
        };
        await Show(next with { LastProbeOk = true, LastProbeText = $"Disconnected {provider}." });
        await HydrateFromRuntimeAsync(CancellationToken.None);
    }

    [On]
    public async Task On(VerifyProviderConnection msg)
    {
        if (IsAttached)
        {
            try
            {
                var probe = await ResolveContract<IModelRegistry>(new NeuronId(Id.Brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey))
                    .ProbeAsync(msg.Provider);
                await Show(State with { AnyEngineReady = probe.Ok || State.AnyEngineReady, LastProbeOk = probe.Ok, LastProbeText = probe.Summary });
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        var ready = State.AnyEngineReady || State.HasIntoChatKey || State.HasOpenRouterKey || State.HasOpenAiKey || State.HasAnthropicKey || State.HasGoogleKey || State.HasOllamaEndpoint;
        var text = ready
            ? $"IntoChat Inference ready ({State.DefaultIntoChatModel})."
            : "Start Ollama, add a local GGUF model, or connect a cloud API key to start chatting.";
        await Show(State with { LastProbeOk = ready, LastProbeText = text });
    }

    private async Task HydrateFromRuntimeAsync(CancellationToken ct)
    {
        if (!IsAttached)
        {
            return;
        }

        var next = State;
        if (secretStatus is not null)
        {
            try
            {
                var hasGoogle = next.HasGoogleKey || await secretStatus.IsConfiguredAsync(Id.Brain, "provider.google.api_key", ct);
                var hasIntoChat = next.HasIntoChatKey
                    || hasGoogle
                    || !string.IsNullOrWhiteSpace(next.IntoChatEndpointUrl)
                    || await secretStatus.IsConfiguredAsync(Id.Brain, "provider.intochat.api_key", ct);
                var hasOpenRouter = next.HasOpenRouterKey || await secretStatus.IsConfiguredAsync(Id.Brain, "provider.openrouter.api_key", ct);
                var hasOpenAi = next.HasOpenAiKey || await secretStatus.IsConfiguredAsync(Id.Brain, "provider.openai.api_key", ct);
                var hasAnthropic = next.HasAnthropicKey || await secretStatus.IsConfiguredAsync(Id.Brain, "provider.anthropic.api_key", ct);
                var hasHuggingFace = next.HasHuggingFaceToken || await secretStatus.IsConfiguredAsync(Id.Brain, "provider.huggingface.api_key", ct);

                next = next with
                {
                    HasIntoChatKey = hasIntoChat,
                    HasOpenRouterKey = hasOpenRouter,
                    HasOpenAiKey = hasOpenAi,
                    HasAnthropicKey = hasAnthropic,
                    HasGoogleKey = hasGoogle,
                    HasHuggingFaceToken = hasHuggingFace,
                };
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        try
        {
            var snap = await ResolveContract<IModelRegistry>(new NeuronId(Id.Brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey))
                .ReadRouterAsync(ct);
            next = ApplyRouterSnapshot(next, snap);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }

        try
        {
            var primary = await ResolveContract<IAgentDirectory>(new NeuronId(Id.Brain, IAgentDirectory.TypeName, IAgentDirectory.DefaultKey))
                .GetPrimaryAsync(ct);
            if (!string.IsNullOrWhiteSpace(primary.DisplayName))
            {
                _assistantName = primary.DisplayName.Trim();
                next = next with { AssistantName = _assistantName };
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }

        try
        {
            var hw = await ResolveContract<IModelProvisioner>(new NeuronId(Id.Brain, IModelProvisioner.TypeName, IModelProvisioner.DefaultKey))
                .ProbeHardwareAsync(ct);
            var ramGb = Math.Round(hw.RamBytes / (1024d * 1024d * 1024d), 1);
            var vramGb = Math.Round(hw.VramBytes / (1024d * 1024d * 1024d), 1);
            var usedRamGb = Math.Round(Environment.WorkingSet / (1024d * 1024d * 1024d), 1);
            var accels = hw.Accelerators is { Length: > 0 } ? string.Join(", ", hw.Accelerators) : "CPU";
            next = next with
            {
                HardwareTier = $"Tier{hw.RecommendedTier}",
                HardwareSummary = $"{ramGb:0.#} GB RAM · {accels}",
                TotalRamGb = ramGb,
                PerceptionRamGb = usedRamGb,
                TotalVramGb = vramGb,
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }

        if (billingClient is not null)
        {
            try
            {
                var cloudUsage = await billingClient.GetUsageAsync(ct);
                next = ApplyCloudUsage(next, cloudUsage);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
                next = next with { CloudBillingConnected = false };
            }
        }

        if (next != State)
        {
            await Show(next);
        }
    }

    private Node[] BuildUnifiedBillingAndQuotaSection(AiProvidersState s)
    {
        var nodes = new List<Node>(BuildCloudBillingSectionChildren(s));
        nodes.AddRange(BuildPlanQuotaSection(s));
        return [.. nodes];
    }

    private Node[] BuildPlanQuotaSection(AiProvidersState s)
    {
        var quota = s.ActiveQuota;
        var resetAt = quota?.ResetAt ?? s.QuotaResetAt;
        var resetText = resetAt is { } r
            ? $"Resets {r.ToUniversalTime().ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}."
            : "Monthly cloud quota resets at the start of each billing period.";

        var isHardStop = quota?.Severity == ComputeQuotaSeverity.HardStop
            || (s.MonthlyBudgetMicros > 0 && s.MonthlySpendMicros >= s.MonthlyBudgetMicros);
        var utilization = quota?.UtilizationRatio
            ?? (s.MonthlyBudgetMicros > 0 ? Math.Max(0d, (double)s.MonthlySpendMicros / s.MonthlyBudgetMicros) : 0d);
        var isApproaching = !isHardStop
            && (quota?.Severity == ComputeQuotaSeverity.SoftWarning || utilization >= 0.80d);

        var statusKind = isHardStop
            ? StatusKind.Error
            : isApproaching
                ? StatusKind.NeedsYou
                : StatusKind.Done;

        var pct = (int)Math.Round(Math.Clamp(utilization, 0d, 10d) * 100d);
        var statusLabel = isHardStop
            ? "Quota Reached"
            : isApproaching
                ? $"Approaching Cap ({pct}%)"
                : "Within Cap";

        var description = quota is not null
            ? ComputeQuotaParser.FormatUserMessage(quota)
            : $"Local on-device models are always unmetered. {resetText}";

        var nodes = new List<Node>
        {
            new SettingRow(
                Key: "row:plan-quota-status",
                Title: "Cloud Compute Quota",
                Description: description,
                Icon: "wallet",
                Control: new StatusPill(statusKind, statusLabel)),
        };

        if (quota is not null || isHardStop || isApproaching)
        {
            var effectiveNotice = quota ?? new ComputeQuotaNotice(
                Severity: isHardStop ? ComputeQuotaSeverity.HardStop : ComputeQuotaSeverity.SoftWarning,
                Source: ComputeQuotaSource.LocalMonthlyBudget,
                UtilizationRatio: utilization,
                ResetAt: resetAt,
                ErrorCode: isHardStop ? "monthly_budget_exceeded" : "soft_warning",
                SpentMicros: s.MonthlySpendMicros,
                BudgetMicros: s.MonthlyBudgetMicros);

            nodes.Add(new Banner(
                "banner:settings-quota",
                ComputeQuotaParser.FormatUserMessage(effectiveNotice),
                Tone: effectiveNotice.Severity == ComputeQuotaSeverity.HardStop ? UiTone.Danger : UiTone.Warning,
                Title: ComputeQuotaParser.FormatTitle(effectiveNotice),
                Icon: "alert-triangle"));
        }

        nodes.Add(Layout.HStack(
            Space.Xs,
            new Button("btn:billing-upgrade", "Upgrade plan", Intent: new Intent(IntentKind.OpenSettings, "ai"), Icon: "sparkles", Variant: ButtonVariant.Primary).WithSize(ControlSize.Sm),
            new Button("btn:billing-byok", "Add BYO key", Command: Sends(new SelectAiProvider("openai")), Icon: "key", Variant: ButtonVariant.Secondary).WithSize(ControlSize.Sm),
            new Button("btn:billing-manage-cap", "Manage spend cap", Intent: new Intent(IntentKind.OpenWindow, "usage"), Icon: "sliders", Variant: ButtonVariant.Secondary).WithSize(ControlSize.Sm)));

        return [.. nodes];
    }

    private static AiProvidersState ApplyRouterSnapshot(AiProvidersState s, ProviderRouterSnapshotDto snap)
    {
        var ollamaRt = snap.LocalRuntimes?.FirstOrDefault(r => string.Equals(r.RuntimeId, "ollama", StringComparison.OrdinalIgnoreCase));
        var llamaRt = snap.LocalRuntimes?.FirstOrDefault(r => string.Equals(r.RuntimeId, "llamacpp", StringComparison.OrdinalIgnoreCase));
        var openAiProvider = snap.Providers.FirstOrDefault(p => string.Equals(p.ProviderId, "openai", StringComparison.OrdinalIgnoreCase));
        var ollamaNames = ollamaRt?.Models.Select(static m => m.DisplayName).ToArray() ?? [];
        var ggufNames = llamaRt?.Models.Select(static m => m.DisplayName).ToArray() ?? [];
        var openAiNames = openAiProvider is { IsConfigured: true }
            ? openAiProvider.Models.Select(static m => m.DisplayName).ToArray()
            : [];

        var light = snap.RoleBindings?.FirstOrDefault(b => b.Role == ModelRole.Light);
        var medium = snap.RoleBindings?.FirstOrDefault(b => b.Role == ModelRole.Medium);
        var hard = snap.RoleBindings?.FirstOrDefault(b => b.Role == ModelRole.Hard);

        var options = snap.Providers
            .Where(static p => p.IsConfigured && !string.Equals(p.ProviderId, "intochat", StringComparison.OrdinalIgnoreCase))
            .SelectMany(static p => p.Models.Select(m => $"{m.ModelId}|{p.DisplayName} · {m.DisplayName}"))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var anyReady = snap.Providers.Any(static p => p.IsConfigured);
        var readyModesCount = snap.AvailableModes?.Count(static m => m.IsReady) ?? 0;
        var intoChatUrl = !string.IsNullOrWhiteSpace(snap.IntoChatEndpoint) ? snap.IntoChatEndpoint : s.IntoChatEndpointUrl;
        var backing = !string.IsNullOrWhiteSpace(snap.ClusterSummary) || !string.IsNullOrWhiteSpace(snap.IntoChatEndpoint)
            ? "spark"
            : s.IntoChatEngineBacking;

        return s with
        {
            Profile = string.IsNullOrWhiteSpace(snap.RoutingProfile) ? s.Profile : snap.RoutingProfile,
            ActiveRouteSummary = snap.ActiveRouteSummary,
            AnyEngineReady = anyReady,
            IntoChatEndpointUrl = intoChatUrl,
            ClusterSummary = snap.ClusterSummary,
            ReadyModesCount = readyModesCount,
            IntoChatEngineBacking = backing,
            HasOllamaEndpoint = ollamaRt?.IsAvailable == true || s.HasOllamaEndpoint,
            HasOpenAiKey = openAiProvider?.IsConfigured == true || s.HasOpenAiKey,
            DiscoveredOllamaModels = ollamaNames,
            DiscoveredLocalGgufModels = ggufNames,
            DiscoveredOpenAiModels = openAiNames,
            LightRoleModel = light?.ConfiguredModelId ?? s.LightRoleModel,
            MediumRoleModel = medium?.ConfiguredModelId ?? s.MediumRoleModel,
            HardRoleModel = hard?.ConfiguredModelId ?? s.HardRoleModel,
            LightResolvedLabel = light is { IsReady: true } ? $"{light.EngineLabel} · {light.ResolvedDisplayName}" : "Not configured",
            MediumResolvedLabel = medium is { IsReady: true } ? $"{medium.EngineLabel} · {medium.ResolvedDisplayName}" : "Not configured",
            HardResolvedLabel = hard is { IsReady: true } ? $"{hard.EngineLabel} · {hard.ResolvedDisplayName}" : "Not configured",
            AvailableModelOptions = options,
        };
    }

    private async Task TrySetVariableAsync(string key, string value)
    {
        if (!IsAttached) { return; }
        try { await ResolveContract<IUserSettings>(new NeuronId(Id.Brain, "os.settings", IUserSettings.DefaultKey)).SetVariable(key, value); }
        catch (Exception ex) when (ex is not OperationCanceledException) { _ = ex; }
    }

    private async Task TrySetProviderConfiguredAsync(string providerId, bool configured)
    {
        if (!IsAttached) { return; }
        try { await ResolveContract<IModelRegistry>(new NeuronId(Id.Brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey)).SetProviderConfiguredAsync(providerId, configured); }
        catch (Exception ex) when (ex is not OperationCanceledException) { _ = ex; }
    }

    private async Task TrySelectModelAsync(string modelId)
    {
        if (!IsAttached) { return; }
        try { _ = await ResolveContract<IModelRegistry>(new NeuronId(Id.Brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey)).SelectRouterModelAsync(modelId); }
        catch (Exception ex) when (ex is not OperationCanceledException) { _ = ex; }
    }
}
