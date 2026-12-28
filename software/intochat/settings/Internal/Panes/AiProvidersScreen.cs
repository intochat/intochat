using IntoChat.Sdk.AI;
using IntoChat.Sdk.Secrets;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Settings.Contracts;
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
    [property: Id(27)] string[]? AvailableModelOptions = null)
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

[GrainType("settings.ai")]
internal sealed class AiProvidersScreen(
    [PersistentState("settings-ai", "brain-state")] IPersistentState<AiProvidersState> state,
    ISecretVaultPort? vault = null,
    ISecretStatus? secretStatus = null)
    : Screen<AiProvidersState>(state), IAiProvidersScreen
{
    private static readonly ComboBoxOption[] Profiles =
    [
        new("balanced", "Balanced"),
        new("local-first", "Local & Private First"),
        new("frontier", "Max Quality"),
    ];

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

        return new("AI & Providers",
            Layout.VStack(
                Space.Lg,
                new Heading("AI & Providers", 2, "IntoChat automatically routes between local and cloud models using Light, Medium, and Hard roles."),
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
                            Description: "Balance latency, local privacy, and frontier reasoning per turn.",
                            Control: new Select("select:routing-profile", "Routing Priority", s.Profile, Profiles, Sends(new SetRoutingProfile()))),
                        new SettingRow(
                            Key: "row:auto-route",
                            Title: "IntoChat Auto-Router",
                            Description: "Automatically selects Light, Medium, or Hard models per turn.",
                            Control: new Toggle("toggle:auto-route", "Auto-Route", s.AutoRouteEnabled, Sends(new SetAutoRoute(!s.AutoRouteEnabled)))),
                        new SettingRow(
                            Key: "row:live-thinking",
                            Title: "Show Live Thinking & Tool Activity",
                            Description: "Streams reasoning steps and tool calls inside Chat.",
                            Control: new Toggle("toggle:live-thinking", "Show Telemetry", s.LiveThinkingTelemetry, Sends(new SetLiveThinkingTelemetry(!s.LiveThinkingTelemetry)))))),
                Layout.Panel(
                    key: "panel:model-roles",
                    title: "Model Roles (Scripts & Auto-Routing)",
                    subtitle: "Scripts and software call ILightModel, IMediumModel, and IHardModel without hardcoding providers.",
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
                    key: "panel:local-engines",
                    title: "On-Device AI (Local Engines)",
                    subtitle: localCount > 0 ? $"{localCount} local engine(s) detected on this machine." : "Start Ollama or place a .gguf model under ~/.intochat/models/llama-cpp.",
                    child: Layout.VStack(
                        Space.Md,
                        new SettingRow(
                            Key: "row:provider:ollama",
                            Title: "Ollama (Local GPU)",
                            Description: ollamaModels.Length > 0
                                ? $"Running · {ollamaModels.Length} model(s): {string.Join(", ", ollamaModels.Take(3))}"
                                : "Not detected · Start Ollama on localhost:11434",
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
                                : "No .gguf models found in ~/.intochat/models/llama-cpp",
                            Control: new Badge(ggufModels.Length > 0 ? $"{ggufModels.Length} ready" : "Not installed", ggufModels.Length > 0 ? "done" : "neutral")))),
                new Expander(
                    Key: "expander:byok-providers",
                    Title: "Cloud & BYOK Providers (Optional)",
                    Subtitle: "Connect IntoChat Cloud, OpenAI, Anthropic, Google Gemini, or OpenRouter.",
                    Icon: "sliders-horizontal",
                    Expanded: false,
                    Content: Layout.VStack(
                        Space.Sm,
                        new Badge(byokCount > 0 ? $"{byokCount} cloud connected" : "Optional · Sealed in PIN-Vault", byokCount > 0 ? "done" : "neutral"),
                        BuildProviderRow("intochat", "IntoChat Cloud / DGX Spark", "Managed Auto, Spark & Deep", "assets/icons/svg/intochat.svg", s.HasIntoChatKey),
                        new TextBox(
                            Key: "textbox:intochat-endpoint",
                            Label: "Self-Hosted / DGX Spark Endpoint URL",
                            Value: s.IntoChatEndpointUrl,
                            Placeholder: "https://spark.intochat.ai/v1/ (leave blank for managed default)",
                            OnSubmit: Sends(new SetIntoChatEndpoint())),
                        BuildProviderRow("openai", "OpenAI", "GPT-4.1 & GPT-4.1 Mini", "assets/icons/svg/openai.svg", s.HasOpenAiKey),
                        BuildProviderRow("anthropic", "Anthropic", "Claude Sonnet 4.6 & Opus 4.6", "assets/icons/svg/anthropic.svg", s.HasAnthropicKey),
                        BuildProviderRow("google", "Google Gemini", "Gemini 2.5 Pro & Flash", "assets/icons/svg/google.svg", s.HasGoogleKey),
                        BuildProviderRow("openrouter", "OpenRouter", "Multi-provider smart failover", "assets/icons/svg/openrouter.svg", s.HasOpenRouterKey),
                        new Button(
                            "btn:open-vault-from-ai",
                            "All API keys are sealed in API Keys & Vault",
                            Intent: new Intent(IntentKind.OpenWindow, "vault-prompt"),
                            Variant: ButtonVariant.Link,
                            Icon: "shield-check")
                            .WithSize(ControlSize.Sm))),
                s.LastProbeText is { Length: > 0 } text
                    ? new StatusPill(s.LastProbeOk ? StatusKind.Done : StatusKind.Error, text)
                    : null));
    }

    private static ComboBoxOption[] BuildRoleSelectOptions(AiProvidersState s)
    {
        var list = new List<ComboBoxOption> { new("auto", "Auto (IntoChat Router)") };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "auto" };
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
            ModelRole.Hard => State with { HardRoleModel = value },
            _ => State with { MediumRoleModel = value },
        };
        if (snap is not null)
        {
            next = ApplyRouterSnapshot(next, snap);
        }

        await Show(next with { LastProbeOk = true, LastProbeText = $"{role} role set to {value}." });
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
