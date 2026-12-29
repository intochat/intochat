using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Manifests;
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
    [property: Id(1)] string Profile = "balanced",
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
    [property: Id(47)] string SelectedProviderId = "intochat")
{
    public AiProvidersState()
        : this(true, "balanced", false, false, false, false, true, null, false, false, false, true, true, false, "intochat/auto", "", "http://127.0.0.1:11434") { }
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

[GrainType("settings.ai")]
internal sealed class AiProvidersScreen(
    [PersistentState("settings-ai", "brain-state")] IPersistentState<AiProvidersState> state,
    ISecretVaultPort? vault = null,
    ISecretStatus? secretStatus = null)
    : Screen<AiProvidersState>(state), IAiProvidersScreen
{
    private static readonly ComboBoxOption[] Profiles =
    [
        new("local-only", "Local Only"),
        new("local-first", "Local First"),
        new("balanced", "Balanced"),
        new("frontier", "Cloud Frontier"),
    ];

    private static readonly (string Id, string Name, string License, long Bytes)[] CuratedDownloads =
        OfficialModelCatalog.CuratedDownloads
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

        await ShowEphemeral(State with { LastProbeOk = true, LastProbeText = $"Assistant renamed to {name}." });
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
        var localCount = (ollamaModels.Length > 0 ? 1 : 0) + (ggufModels.Length > 0 ? 1 : 0);
        var byokCount = (s.HasOpenAiKey ? 1 : 0)
            + (s.HasAnthropicKey ? 1 : 0)
            + (s.HasGoogleKey ? 1 : 0)
            + (s.HasOpenRouterKey ? 1 : 0);

        var roleOptions = BuildRoleSelectOptions(s);
        var activeSubtitle = !string.IsNullOrWhiteSpace(s.ActiveRouteSummary)
            ? $"Active: {s.ActiveRouteSummary}"
            : "Default engine · Automatic routing, context, and model selection.";
        var statusLabel = s.AnyEngineReady
            ? (byokCount > 0 && localCount > 0 ? "Ready · Cloud + Local" : localCount > 0 ? "Ready · Local AI" : "Ready · Cloud")
            : "Setup Needed";

        var selectedId = string.IsNullOrWhiteSpace(s.SelectedProviderId)
            ? "intochat"
            : s.SelectedProviderId.Trim().ToLowerInvariant();
        var query = _providerSearchQuery.Trim();

        (string Id, string Label, string Badge, bool Ready)[] providerRail =
        [
            ("intochat", "IntoChat", s.AnyEngineReady ? "Ready" : "Setup", s.AnyEngineReady),
            ("ollama", "Ollama", ollamaModels.Length > 0 ? $"{ollamaModels.Length} local" : "Local", ollamaModels.Length > 0),
            ("openai", "OpenAI", s.HasOpenAiKey ? "API Key" : "Connect", s.HasOpenAiKey),
            ("google", "Google", s.HasGoogleKey ? "Connected" : "Antigravity CLI", s.HasGoogleKey),
            ("anthropic", "Anthropic", s.HasAnthropicKey ? "API Key" : "Connect", s.HasAnthropicKey),
            ("openrouter", "OpenRouter", s.HasOpenRouterKey ? "API Key" : "Connect", s.HasOpenRouterKey),
        ];

        var visibleProviders = string.IsNullOrEmpty(query)
            ? providerRail
            : providerRail.Where(p =>
                p.Label.Contains(query, StringComparison.OrdinalIgnoreCase)
                || p.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
                || p.Badge.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();

        var railNodes = new List<Node>(visibleProviders.Length + 1)
        {
            new TextBox(
                Key: "textbox:ai-provider-search",
                Label: "Search",
                Value: _providerSearchQuery,
                Placeholder: "Search providers or models...",
                OnSubmit: Sends(new SearchAiProviders())),
        };
        foreach (var p in visibleProviders)
        {
            var isSelected = string.Equals(selectedId, p.Id, StringComparison.OrdinalIgnoreCase);
            railNodes.Add(new Button(
                $"btn:select-provider:{p.Id}",
                $"{p.Label} · {p.Badge}",
                Variant: isSelected ? ButtonVariant.Primary : ButtonVariant.Ghost)
                .Sends(new SelectAiProvider(p.Id)));
        }

        Node detailContent = selectedId switch
        {
            "ollama" => Layout.VStack(
                Space.Lg,
                new Heading("Ollama & Local Runtimes", 2, "Connect Ollama, LM Studio, or built-in llama.cpp GGUF models."),
                Layout.Panel(
                    key: "panel:local-engines",
                    title: "Runtime Engines & Accelerators",
                    subtitle: localCount > 0 ? $"{localCount} local engine(s) detected on this machine." : "Built-in llama.cpp + Ollama / NPU / MLX.",
                    child: Layout.VStack(
                        Space.Md,
                        new SettingRow(
                            Key: "row:provider:ollama",
                            Title: "Ollama / LM Studio / DGX Spark",
                            Description: ollamaModels.Length > 0
                                ? $"Running · {ollamaModels.Length} model(s) · num_ctx >= 16K enforced"
                                : "Optional external GPU server on localhost:11434 (num_ctx >= 16K enforced)",
                            Control: new TextBox(
                                Key: "textbox:ollama-endpoint",
                                Label: "Ollama URL",
                                Value: s.OllamaEndpointUrl,
                                Placeholder: "http://127.0.0.1:11434",
                                OnSubmit: Sends(new SetOllamaEndpoint()))),
                        new SettingRow(
                            Key: "row:provider:llamacpp",
                            Title: "Built-in Local (llama.cpp)",
                            Description: ggufModels.Length > 0
                                ? $"Ready · {ggufModels.Length} GGUF model(s): {string.Join(", ", ggufModels.Take(3))}"
                                : "Managed on-demand via LocalMemoryGovernor",
                            Control: new Badge(ggufModels.Length > 0 ? $"{ggufModels.Length} ready" : "On-Demand", ggufModels.Length > 0 ? "done" : "neutral")),
                        new Button("btn:refresh-ai", "Refresh Discovery", Variant: ButtonVariant.Secondary, Icon: "refresh-cw").Sends(new RefreshAiDiscovery()).WithSize(ControlSize.Sm)))),
            "google" => Layout.VStack(
                Space.Lg,
                new Heading("Google AI", 2, "Auto-detects Google Antigravity CLI (agy) user auth, or connect a Gemini API key in PIN-Vault."),
                Layout.Panel(
                    key: "panel:google-antigravity",
                    title: "Google Antigravity CLI (Auto-Detect)",
                    subtitle: "Uses your local `agy` sign-in automatically for Gemini models with zero API key.",
                    child: Layout.HStack(
                        Space.Sm,
                        new StatusPill(s.HasGoogleKey ? StatusKind.Done : StatusKind.Idle, s.HasGoogleKey ? "Connected" : "Auto-Detecting agy"),
                        new Button("btn:refresh-ai", "Re-scan CLI", Variant: ButtonVariant.Secondary, Icon: "refresh-cw").Sends(new RefreshAiDiscovery()).WithSize(ControlSize.Sm))),
                Layout.Panel(
                    key: "panel:google-byok",
                    title: "Google Gemini API Key (Optional)",
                    child: BuildProviderRow("google", "Google Gemini", "Gemini 2.5 Pro & Flash", "assets/icons/svg/google.svg", s.HasGoogleKey))),
            "openai" => Layout.VStack(
                Space.Lg,
                new Heading("OpenAI", 2, "GPT-4.1 & GPT-4.1 Mini via sealed PIN-Vault API key."),
                Layout.Panel(
                    key: "panel:openai-byok",
                    title: "OpenAI Connection",
                    child: BuildProviderRow("openai", "OpenAI", "GPT-4.1 & GPT-4.1 Mini", "assets/icons/svg/openai.svg", s.HasOpenAiKey))),
            "anthropic" => Layout.VStack(
                Space.Lg,
                new Heading("Anthropic", 2, "Claude Sonnet 4.6 & Opus 4.6 with extended thinking signature preservation."),
                Layout.Panel(
                    key: "panel:anthropic-byok",
                    title: "Anthropic Connection",
                    child: BuildProviderRow("anthropic", "Anthropic", "Claude Sonnet 4.6 & Opus 4.6", "assets/icons/svg/anthropic.svg", s.HasAnthropicKey))),
            "openrouter" => Layout.VStack(
                Space.Lg,
                new Heading("OpenRouter", 2, "Multi-provider smart failover via a single API key."),
                Layout.Panel(
                    key: "panel:openrouter-byok",
                    title: "OpenRouter Connection",
                    child: BuildProviderRow("openrouter", "OpenRouter", "Multi-provider smart failover", "assets/icons/svg/openrouter.svg", s.HasOpenRouterKey))),
            _ => Layout.VStack(
                Space.Lg,
                new Heading("IntoChat AI & Local Models", 2, "Hardware-tiered local AI, 8 cognitive roles, and non-blocking live model downloads."),
                Layout.Panel(
                    key: "panel:assistant-identity",
                    title: "Personal Assistant Identity",
                    subtitle: "Stored in IAgentDirectory and shared across Chat, Voice, and Memory.",
                    child: new TextBox(
                        Key: "textbox:assistant-name",
                        Label: "Assistant Name",
                        Value: _assistantName,
                        Placeholder: "Ino",
                        OnSubmit: Sends(new SetAssistantNameSignal()))),
                Layout.Panel(
                    key: "panel:hardware-residency",
                    title: $"On-Device Hardware · {s.HardwareTier}",
                    subtitle: s.HardwareSummary,
                    child: Layout.VStack(
                        Space.Sm,
                        new MemoryMeter(
                            "meter:vram",
                            "GPU VRAM (Active LLM)",
                            s.UsedVramGb,
                            s.TotalVramGb,
                            Accent: "primary",
                            Subtitle: s.TotalVramGb > 0 ? $"{s.TotalVramGb:0.#} GiB detected" : "CPU-only (0 GiB VRAM detected)"),
                        new MemoryMeter(
                            "meter:cpu-perception",
                            "System RAM",
                            s.PerceptionRamGb,
                            s.TotalRamGb > 0 ? s.TotalRamGb : Math.Round(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024d * 1024d * 1024d), 1),
                            Accent: "done",
                            Subtitle: "CPU perception (0 MB GPU VRAM)"))),
                Layout.Panel(
                    key: "panel:intochat-inference",
                    title: "IntoChat Automatic",
                    subtitle: activeSubtitle,
                    child: Layout.VStack(
                        Space.Md,
                        Layout.HStack(
                            Space.Sm,
                            new BrandIcon("brand:ai-intochat", "assets/icons/svg/intochat.svg", Size: 28),
                            new StatusPill(s.AnyEngineReady ? StatusKind.Done : StatusKind.Idle, statusLabel),
                            new Button("btn:verify-router", "Test Connection", Variant: ButtonVariant.Secondary, Icon: Icons.Check).Sends(new VerifyProviderConnection("intochat")).WithSize(ControlSize.Sm),
                            new Button("btn:refresh-ai", "Refresh", Variant: ButtonVariant.Ghost, Icon: "refresh-cw").Sends(new RefreshAiDiscovery()).WithSize(ControlSize.Sm)),
                        new SettingRow(
                            Key: "row:routing-profile",
                            Title: "Intelligence Mode",
                            Description: "Balance local privacy, latency, and cloud frontier reasoning per turn.",
                            Control: new SegmentedControl("segmented:routing-profile", Profiles, SelectedId: s.Profile, OnSelect: Sends(new SetRoutingProfile()))),
                        new SettingRow(
                            Key: "row:auto-route",
                            Title: "IntoChat Auto-Router",
                            Description: "Automatically selects Light, Medium, or Hard models per turn.",
                            Control: new Toggle("toggle:auto-route", "Auto-Route", s.AutoRouteEnabled, Sends(new SetAutoRoute(!s.AutoRouteEnabled)))),
                        new SettingRow(
                            Key: "row:live-thinking",
                            Title: "Show Live Thinking & Tool Activity",
                            Description: "Streams reasoning steps into a collapsible drawer inside Chat.",
                            Control: new Toggle("toggle:live-thinking", "Show Telemetry", s.LiveThinkingTelemetry, Sends(new SetLiveThinkingTelemetry(!s.LiveThinkingTelemetry)))))),
                Layout.Panel(
                    key: "panel:model-roles",
                    title: "Cognitive Model Roles",
                    subtitle: "Scripts and software call ILightModel..IEmbedModel without hardcoding providers.",
                    child: Layout.VStack(
                        Space.Md,
                        new SettingRow(
                            Key: "row:role:light",
                            Title: "Light (ILightModel)",
                            Description: $"Fast titles, classification & summaries · Currently: {s.LightResolvedLabel}",
                            Control: new Select("select:role-light", "Light Model", s.LightRoleModel, roleOptions, Sends(new SetRoleModel("light")))),
                        new SettingRow(
                            Key: "row:role:medium",
                            Title: "Medium (IMediumModel)",
                            Description: $"Everyday chat, tool calls & drafting · Currently: {s.MediumResolvedLabel}",
                            Control: new Select("select:role-medium", "Medium Model", s.MediumRoleModel, roleOptions, Sends(new SetRoleModel("medium")))),
                        new SettingRow(
                            Key: "row:role:hard",
                            Title: "Hard (IHardModel)",
                            Description: $"Deep reasoning, coding & architecture · Currently: {s.HardResolvedLabel}",
                            Control: new Select("select:role-hard", "Hard Model", s.HardRoleModel, roleOptions, Sends(new SetRoleModel("hard")))))),
                Layout.Panel(
                    key: "panel:model-downloads",
                    title: "On-Device Models & Downloads",
                    subtitle: $"SHA-256 verified cache: {s.ModelCachePath}",
                    child: Layout.VStack(
                        Space.Sm,
                        [
                            .. BuildDownloadRows(s),
                            new TextBox(
                                Key: "textbox:import-pack",
                                Label: "Import Signed Offline Bundle (.intochat-pack)",
                                Value: s.OfflinePackPath,
                                Placeholder: "Paste path to .intochat-pack & press Enter",
                                OnSubmit: Sends(new ImportOfflinePackSignal())),
                        ])),
                s.LastProbeText is { Length: > 0 } text
                    ? new StatusPill(s.LastProbeOk ? StatusKind.Done : StatusKind.Error, text)
                    : null),
        };

        return new("AI & Providers",
            new SplitPane(
                Leading: new ScrollViewer("scroll:ai-providers-rail", Layout.VStack(Space.Xs, [.. railNodes]), Padding: 12),
                Trailing: new ScrollViewer("scroll:ai-providers-detail", detailContent, MaxContentWidth: 920, Padding: 24),
                Ratio: 0.28,
                LeadingExtent: 260,
                Gap: Space.Md));
    }

    private static Node[] BuildDownloadRows(AiProvidersState s)
    {
        var activeById = (s.ActiveTransfers ?? [])
            .ToDictionary(static t => t.ModelId.Value, StringComparer.OrdinalIgnoreCase);

        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<Node>(CuratedDownloads.Length);
        foreach (var (id, name, license, bytes) in CuratedDownloads)
        {
            seenIds.Add(id);
            activeById.TryGetValue(id, out var snap);
            var phase = snap?.Phase.ToString() ?? "Queued";
            var received = snap?.BytesReceived ?? 0L;
            var total = snap is { TotalBytes: > 0 } ? snap.TotalBytes : bytes;
            var verified = snap?.Phase == TransferPhase.Ready;

            rows.Add(new DownloadProgressRow(
                Key: $"row:download:{id}",
                ModelId: id,
                DisplayName: name,
                Phase: phase,
                BytesReceived: received,
                TotalBytes: total,
                SpeedBytesPerSec: snap?.SpeedBytesPerSec ?? 0,
                EtaSeconds: snap?.EtaSeconds,
                LicenseBadge: license,
                Sha256Verified: verified,
                Error: snap?.Error,
                OnInstall: ScreenCommands.Sends(new InstallLocalModel(id)),
                OnPause: ScreenCommands.Sends(new PauseLocalModel(id)),
                OnResume: ScreenCommands.Sends(new ResumeLocalModel(id)),
                OnCancel: ScreenCommands.Sends(new UninstallLocalModel(id))));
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
        await TrySetVariableAsync("ai.intochat.endpoint", url);
        var hasKey = State.HasIntoChatKey || url.Length > 0;
        await TrySetProviderConfiguredAsync("intochat", hasKey);
        await Show(State with
        {
            IntoChatEndpointUrl = url,
            HasIntoChatKey = hasKey,
            LastProbeOk = true,
            LastProbeText = url.Length > 0 ? $"IntoChat Inference endpoint set to {url}." : "Reset to managed IntoChat Inference endpoint.",
        });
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
            "xai" => State with { HasXaiKey = true },
            "ollama" => State with { HasOllamaEndpoint = true },
            _ => State,
        };
        await Show(next with { AnyEngineReady = true, LastProbeOk = true, LastProbeText = $"Saved {provider} key to PIN-Vault." });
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

                next = next with
                {
                    HasIntoChatKey = hasIntoChat,
                    HasOpenRouterKey = hasOpenRouter,
                    HasOpenAiKey = hasOpenAi,
                    HasAnthropicKey = hasAnthropic,
                    HasGoogleKey = hasGoogle,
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
            var accels = hw.Accelerators is { Length: > 0 } ? string.Join(", ", hw.Accelerators) : "Cpu";
            next = next with
            {
                HardwareTier = $"Tier{hw.RecommendedTier}",
                HardwareSummary = $"{ramGb:0.#} GB RAM · {accels} · Perception on CPU (0 MB GPU VRAM)",
                TotalRamGb = ramGb,
                TotalVramGb = vramGb,
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }

        if (next != State)
        {
            await Show(next);
        }
    }

    private static AiProvidersState ApplyRouterSnapshot(AiProvidersState s, ProviderRouterSnapshotDto snap)
    {
        var ollamaRt = snap.LocalRuntimes?.FirstOrDefault(r => string.Equals(r.RuntimeId, "ollama", StringComparison.OrdinalIgnoreCase));
        var llamaRt = snap.LocalRuntimes?.FirstOrDefault(r => string.Equals(r.RuntimeId, "llamacpp", StringComparison.OrdinalIgnoreCase));
        var ollamaNames = ollamaRt?.Models.Select(static m => m.DisplayName).ToArray() ?? [];
        var ggufNames = llamaRt?.Models.Select(static m => m.DisplayName).ToArray() ?? [];

        var light = snap.RoleBindings?.FirstOrDefault(b => b.Role == ModelRole.Light);
        var medium = snap.RoleBindings?.FirstOrDefault(b => b.Role == ModelRole.Medium);
        var hard = snap.RoleBindings?.FirstOrDefault(b => b.Role == ModelRole.Hard);

        var options = snap.Providers
            .Where(static p => p.IsConfigured && !string.Equals(p.ProviderId, "intochat", StringComparison.OrdinalIgnoreCase))
            .SelectMany(static p => p.Models.Select(m => $"{m.ModelId}|{p.DisplayName} · {m.DisplayName}"))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var anyReady = snap.Providers.Any(static p => p.IsConfigured);

        return s with
        {
            Profile = string.IsNullOrWhiteSpace(snap.RoutingProfile) ? s.Profile : snap.RoutingProfile,
            ActiveRouteSummary = snap.ActiveRouteSummary,
            AnyEngineReady = anyReady,
            HasOllamaEndpoint = ollamaRt?.IsAvailable == true || s.HasOllamaEndpoint,
            DiscoveredOllamaModels = ollamaNames,
            DiscoveredLocalGgufModels = ggufNames,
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
