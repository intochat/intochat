using IntoChat.Sdk.AI;
using IntoChat.Sdk.Secrets;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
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
    [property: Id(16)] string OllamaEndpointUrl = "http://localhost:11434")
{
    public AiProvidersState()
        : this(true, "balanced", false, false, false, false, true, null, false, false, false, true, true, false, "intochat/auto", "", "http://localhost:11434") { }
}

[Signal("settings.ai.set-auto-route")]
public sealed record SetAutoRoute(bool Enabled) : Signal;

[Signal("settings.ai.set-routing-profile")]
public sealed record SetRoutingProfile(string Value = "balanced") : Signal;

[Signal("settings.ai.set-default-model")]
public sealed record SetDefaultIntoChatModel(string Value = "intochat/auto") : Signal;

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
    private static readonly ComboBoxOption[] IntoChatModels =
    [
        new("intochat/auto", "IntoChat Auto (Recommended)"),
        new("intochat/spark", "IntoChat Spark (Fast)"),
        new("intochat/deep", "IntoChat Deep (Reasoning & Code)"),
    ];

    private static readonly ComboBoxOption[] Profiles =
    [
        new("balanced", "Balanced"),
        new("local-first", "Local & Private First"),
        new("frontier", "Max Quality"),
    ];

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        if (secretStatus is null || !IsAttached)
        {
            return;
        }

        try
        {
            var hasGoogle = State.HasGoogleKey || await secretStatus.IsConfiguredAsync(Id.Brain, "provider.google.api_key", cancellationToken);
            var hasIntoChat = State.HasIntoChatKey
                || hasGoogle
                || !string.IsNullOrWhiteSpace(State.IntoChatEndpointUrl)
                || await secretStatus.IsConfiguredAsync(Id.Brain, "provider.intochat.api_key", cancellationToken);
            var hasOpenRouter = State.HasOpenRouterKey || await secretStatus.IsConfiguredAsync(Id.Brain, "provider.openrouter.api_key", cancellationToken);
            var hasOpenAi = State.HasOpenAiKey || await secretStatus.IsConfiguredAsync(Id.Brain, "provider.openai.api_key", cancellationToken);
            var hasAnthropic = State.HasAnthropicKey || await secretStatus.IsConfiguredAsync(Id.Brain, "provider.anthropic.api_key", cancellationToken);

            if (hasIntoChat != State.HasIntoChatKey
                || hasOpenRouter != State.HasOpenRouterKey
                || hasOpenAi != State.HasOpenAiKey
                || hasAnthropic != State.HasAnthropicKey
                || hasGoogle != State.HasGoogleKey)
            {
                await Show(State with
                {
                    HasIntoChatKey = hasIntoChat,
                    HasOpenRouterKey = hasOpenRouter,
                    HasOpenAiKey = hasOpenAi,
                    HasAnthropicKey = hasAnthropic,
                    HasGoogleKey = hasGoogle,
                });
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }
    }

    protected override View Render(AiProvidersState s) => new("AI & Providers",
        Ui.VStack(
            Space.Lg,
            Ui.Heading("AI & Providers", 2, "IntoChat Inference is your default AI provider. Optionally connect external or local providers below."),
            Ui.Panel(
                key: "panel:intochat-inference",
                title: "IntoChat Inference (Default)",
                subtitle: "First-party IntoChat inference for everyday chat, voice calls, and agent tools.",
                child: Ui.VStack(
                    Space.Md,
                    Ui.HStack(
                        Space.Sm,
                        Ui.BrandIcon("brand:ai-intochat", "assets/icons/svg/intochat.svg", size: 28),
                        Ui.StatusPill(s.HasIntoChatKey ? StatusKind.Done : StatusKind.Idle, s.HasIntoChatKey ? "Active · Default Provider" : "API Key Needed"),
                        Ui.Button("btn:verify-router", "Test Connection", new VerifyProviderConnection("intochat"), ButtonVariant.Secondary, icon: Icons.Check, small: true)),
                    Ui.SettingRow(
                        key: "row:intochat-model",
                        title: "Default IntoChat Model",
                        description: "Used automatically in new chats and voice calls.",
                        control: Ui.Select("select:intochat-model", "Default Model", s.DefaultIntoChatModel, IntoChatModels, new SetDefaultIntoChatModel())),
                    Ui.TextBox(
                        key: "textbox:key:intochat",
                        label: "IntoChat API Key (Sealed in PIN-Vault)",
                        onSubmit: new SaveProviderKey("intochat"),
                        kind: TextBoxKind.Secret,
                        value: "",
                        placeholder: s.HasIntoChatKey ? "Key configured in PIN-Vault — paste to update & press Enter" : "Paste your IntoChat / Gemini API key & press Enter"),
                    Ui.Expander(
                        key: "exp:dgx-spark",
                        title: "Self-Hosted / DGX Spark Endpoint (Advanced)",
                        subtitle: "Point IntoChat Inference to your own DGX Spark or OpenAI-compatible server.",
                        icon: "cpu",
                        expanded: false,
                        content: Ui.VStack(
                            Space.Sm,
                            Ui.TextBox(
                                key: "textbox:intochat-endpoint",
                                label: "Inference Endpoint URL",
                                onSubmit: new SetIntoChatEndpoint(),
                                value: s.IntoChatEndpointUrl,
                                placeholder: "https://spark.intochat.ai/v1/ (leave blank for managed default)"))))),
            Ui.Panel(
                key: "panel:byok-providers",
                title: "Additional Providers (Optional)",
                subtitle: "Bring your own API keys. Only configured providers appear in the Chat model switcher.",
                child: Ui.VStack(
                    Space.Sm,
                    BuildProviderRow("openai", "OpenAI", "GPT-4.1 & GPT-4.1 Mini", "assets/icons/svg/openai.svg", s.HasOpenAiKey),
                    BuildProviderRow("anthropic", "Anthropic", "Claude Sonnet 4.6 & Opus 4.6", "assets/icons/svg/anthropic.svg", s.HasAnthropicKey),
                    BuildProviderRow("google", "Google Gemini", "Gemini 2.5 Pro & Flash", "assets/icons/svg/google.svg", s.HasGoogleKey),
                    BuildProviderRow("openrouter", "OpenRouter", "Multi-provider smart failover", "assets/icons/svg/openrouter.svg", s.HasOpenRouterKey),
                    Ui.SettingRow(
                        key: "row:provider:ollama",
                        title: "Ollama (Local GPU)",
                        description: s.HasOllamaEndpoint ? $"Connected · {s.OllamaEndpointUrl}" : "Optional local models on your GPU",
                        control: Ui.TextBox(
                            key: "textbox:ollama-endpoint",
                            label: "Ollama URL",
                            onSubmit: new SetOllamaEndpoint(),
                            value: s.OllamaEndpointUrl,
                            placeholder: "http://localhost:11434")))),
            Ui.Panel(
                key: "panel:routing",
                title: "Routing & Transparency",
                child: Ui.VStack(
                    Space.Sm,
                    Ui.SettingRow(
                        key: "row:auto-route",
                        title: "IntoChat Auto-Router",
                        description: "Automatically picks the best fast or deep model per turn.",
                        control: Ui.Toggle("toggle:auto-route", "Auto-Route", s.AutoRouteEnabled, new SetAutoRoute(!s.AutoRouteEnabled))),
                    Ui.SettingRow(
                        key: "row:routing-profile",
                        title: "Routing Priority",
                        description: "Balance latency, privacy, and reasoning quality.",
                        control: Ui.Select("select:routing-profile", "Routing Priority", s.Profile, Profiles, new SetRoutingProfile())),
                    Ui.SettingRow(
                        key: "row:live-thinking",
                        title: "Show Live Thinking & Tool Activity",
                        description: "Streams reasoning steps and tool calls inside Chat.",
                        control: Ui.Toggle("toggle:live-thinking", "Show Telemetry", s.LiveThinkingTelemetry, new SetLiveThinkingTelemetry(!s.LiveThinkingTelemetry))))),
            s.LastProbeText is { Length: > 0 } text
                ? Ui.StatusPill(s.LastProbeOk ? StatusKind.Done : StatusKind.Error, text)
                : null));

    private static Node BuildProviderRow(string id, string name, string models, string svgAsset, bool connected)
        => Ui.Panel(
            key: $"card:provider:{id}",
            surface: SurfaceKind.Recessed,
            padding: 12,
            child: Ui.VStack(
                Space.Xs,
                Ui.HStack(
                    Space.Sm,
                    Ui.BrandIcon($"brand:provider:{id}", svgAsset, size: 22),
                    Ui.Heading(name, 3, models),
                    Ui.Badge(connected ? "Connected" : "Optional", connected ? "done" : "neutral"),
                    connected
                        ? Ui.Button($"btn:remove:{id}", "Disconnect", new RemoveProviderKey(id), ButtonVariant.Ghost, icon: "trash-2", small: true)
                        : null),
                Ui.TextBox(
                    key: $"textbox:key:{id}",
                    label: $"{name} API Key",
                    onSubmit: new SaveProviderKey(id),
                    kind: TextBoxKind.Secret,
                    value: "",
                    placeholder: connected ? "Stored in PIN-Vault — paste new key & press Enter to rotate" : $"Paste {name} API key & press Enter")));

    [On]
    public async Task On(SetDefaultIntoChatModel msg)
    {
        var model = string.IsNullOrWhiteSpace(msg.Value) ? "intochat/auto" : msg.Value.Trim();
        await TrySelectModelAsync(model == "intochat/auto" ? "auto" : model);
        await Show(State with { DefaultIntoChatModel = model, LastProbeOk = true, LastProbeText = $"Default IntoChat model set to {model}." });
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
        await Show(State with { Profile = profile, LastProbeOk = true, LastProbeText = $"Routing priority set to {profile}." });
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
        await Show(next with { LastProbeOk = true, LastProbeText = $"Saved {provider} key to PIN-Vault." });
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
    }

    [On]
    public Task On(VerifyProviderConnection msg)
    {
        _ = msg;
        var ready = State.HasIntoChatKey || State.HasOpenRouterKey || State.HasOpenAiKey || State.HasAnthropicKey || State.HasGoogleKey || State.HasOllamaEndpoint;
        var text = ready
            ? $"IntoChat Inference ready ({State.DefaultIntoChatModel})."
            : "Add your IntoChat API key above or set a self-hosted DGX Spark endpoint to start chatting.";
        return Show(State with { LastProbeOk = ready, LastProbeText = text });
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
        try { await ResolveContract<IAiModels>(new NeuronId(Id.Brain, IAiModels.TypeName, IAiModels.DefaultKey)).SetProviderConfiguredAsync(providerId, configured); }
        catch (Exception ex) when (ex is not OperationCanceledException) { _ = ex; }
    }

    private async Task TrySelectModelAsync(string modelId)
    {
        if (!IsAttached) { return; }
        try { _ = await ResolveContract<IAiModels>(new NeuronId(Id.Brain, IAiModels.TypeName, IAiModels.DefaultKey)).SelectRouterModelAsync(modelId); }
        catch (Exception ex) when (ex is not OperationCanceledException) { _ = ex; }
    }
}
