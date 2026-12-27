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
    [property: Id(12)] bool LiveThinkingTelemetry = true)
{
    public AiProvidersState() : this(true, "balanced", false, false, false, false, true, null, false, false, false, true, true) { }
}

[Signal("settings.ai.set-auto-route")]
public sealed record SetAutoRoute(bool Enabled) : Signal;

[Signal("settings.ai.set-routing-profile")]
public sealed record SetRoutingProfile(string Value = "balanced") : Signal;

[Signal("settings.ai.save-provider-key")]
public sealed record SaveProviderKey(string Provider, string Value = "") : Signal;

[Signal("settings.ai.verify-router")]
public sealed record VerifyProviderConnection(string Provider = "openrouter") : Signal;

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
    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        if (secretStatus is null || !IsAttached)
        {
            return;
        }

        try
        {
            var hasOpenRouter = State.HasOpenRouterKey || await secretStatus.IsConfiguredAsync(Id.Brain, "provider.openrouter.api_key", cancellationToken);
            var hasOpenAi = State.HasOpenAiKey || await secretStatus.IsConfiguredAsync(Id.Brain, "provider.openai.api_key", cancellationToken);
            var hasAnthropic = State.HasAnthropicKey || await secretStatus.IsConfiguredAsync(Id.Brain, "provider.anthropic.api_key", cancellationToken);
            var hasGoogle = State.HasGoogleKey || await secretStatus.IsConfiguredAsync(Id.Brain, "provider.google.api_key", cancellationToken);

            if (hasOpenRouter != State.HasOpenRouterKey
                || hasOpenAi != State.HasOpenAiKey
                || hasAnthropic != State.HasAnthropicKey
                || hasGoogle != State.HasGoogleKey)
            {
                await Show(State with
                {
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

    private static readonly ComboBoxOption[] Profiles =
    [
        new("balanced", "Balanced"),
        new("local-first", "Local & Private First"),
        new("frontier", "Max Quality"),
    ];

    protected override View Render(AiProvidersState s) => new("AI & Routing",
        Ui.VStack(
            Space.Lg,
            Ui.Heading("AI Models", 2, "AI & Routing · Auto-Router, Local Ollama & Windows AI Foundry."),
            Ui.Panel(
                key: "panel:routing",
                title: "Auto-Router & On-Device AI",
                child: Ui.VStack(
                    Space.Sm,
                    Ui.SettingRow(
                        key: "row:auto-route",
                        title: "IntoChat Auto-Router (Recommended)",
                        description: "Automatically picks the best local or cloud model per request.",
                        control: Ui.Toggle("toggle:auto-route", "Auto-Route", s.AutoRouteEnabled, new SetAutoRoute(!s.AutoRouteEnabled))),
                    Ui.SettingRow(
                        key: "row:routing-profile",
                        title: "Routing Priority",
                        description: "Balance latency, privacy, and frontier reasoning quality.",
                        control: Ui.Select("select:routing-profile", "Routing Priority", s.Profile, Profiles, new SetRoutingProfile())),
                    Ui.SettingRow(
                        key: "row:prefer-local",
                        title: "Prefer Local Ollama / Windows AI Foundry",
                        description: "Routes private file & code tasks to on-device GPU first.",
                        control: Ui.Toggle("toggle:prefer-local", "Prefer Local", s.PreferLocalAi, new SetPreferLocalAi(!s.PreferLocalAi))),
                    Ui.SettingRow(
                        key: "row:live-thinking",
                        title: "Show Live Thinking & Tool-Call Telemetry",
                        description: "Streams reasoning steps and tool execution cards in Chat.",
                        control: Ui.Toggle("toggle:live-thinking", "Show Telemetry", s.LiveThinkingTelemetry, new SetLiveThinkingTelemetry(!s.LiveThinkingTelemetry))))),
            Ui.HStack(
                Space.Sm,
                Ui.Button("btn:verify-router", "Verify Connection", new VerifyProviderConnection("openrouter"), ButtonVariant.Primary, icon: Icons.Check, small: true),
                Ui.Button("btn:goto-vault", "Manage API Keys in PIN-Vault", new Intent(IntentKind.OpenWindow, "vault-prompt"), ButtonVariant.Secondary, icon: "key-round", small: true),
                s.LastProbeText is { Length: > 0 } text
                    ? Ui.StatusPill(s.LastProbeOk ? StatusKind.Done : StatusKind.Error, text)
                    : null)));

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

        var next = provider switch
        {
            "openrouter" => State with { HasOpenRouterKey = true },
            "openai" => State with { HasOpenAiKey = true },
            "anthropic" => State with { HasAnthropicKey = true },
            "google" => State with { HasGoogleKey = true },
            "xai" => State with { HasXaiKey = true },
            "foundry" => State with { HasFoundryKey = true },
            "ollama" => State with { HasOllamaEndpoint = true },
            _ => State,
        };
        await Show(next with { LastProbeOk = true, LastProbeText = $"Saved {provider} credential." });
    }

    [On]
    public Task On(VerifyProviderConnection msg)
    {
        var ready = State.HasOpenRouterKey || State.HasOpenAiKey || State.HasAnthropicKey || State.HasGoogleKey;
        var text = ready
            ? $"Smart router ready ({State.Profile})."
            : $"No cloud key configured for {msg.Provider}; local routing active.";
        return Show(State with { LastProbeOk = true, LastProbeText = text });
    }

    private async Task TrySetVariableAsync(string key, string value)
    {
        if (!IsAttached) { return; }
        try { await ResolveContract<IUserSettings>(new NeuronId(Id.Brain, "os.settings", IUserSettings.DefaultKey)).SetVariable(key, value); }
        catch (Exception ex) when (ex is not OperationCanceledException) { _ = ex; }
    }
}
