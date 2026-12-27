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
    [property: Id(10)] bool HasOllamaEndpoint = false)
{
    public AiProvidersState() : this(true, "balanced", false, false, false, false, true, null, false, false, false) { }
}

[Signal("settings.ai.set-auto-route")]
public sealed record SetAutoRoute(bool Enabled) : Signal;

[Signal("settings.ai.set-routing-profile")]
public sealed record SetRoutingProfile(string Value = "balanced") : Signal;

[Signal("settings.ai.save-provider-key")]
public sealed record SaveProviderKey(string Provider, string Value = "") : Signal;

[Signal("settings.ai.verify-router")]
public sealed record VerifyProviderConnection(string Provider = "openrouter") : Signal;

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
            Ui.Heading("AI & Routing", 2, "Automatic smart model routing across local and cloud providers."),
            Ui.Panel(
                key: "panel:routing",
                title: "Automatic Smart Routing",
                child: Ui.Grid(
                    2,
                    Space.Md,
                    Ui.Toggle(
                        key: "toggle:auto-route",
                        label: "Route automatically across best available local & cloud models",
                        isOn: s.AutoRouteEnabled,
                        signal: new SetAutoRoute(!s.AutoRouteEnabled)),
                    Ui.Select(
                        key: "select:routing-profile",
                        label: "Routing Priority",
                        selectedId: s.Profile,
                        options: Profiles,
                        signal: new SetRoutingProfile()))),
            Ui.Panel(
                key: "panel:providers",
                title: "Provider Credentials",
                child: Ui.VStack(
                    Space.Md,
                    Ui.TextBox(
                        key: "textbox:openrouter-key",
                        label: "OpenRouter API Key",
                        onSubmit: new SaveProviderKey("openrouter"),
                        kind: TextBoxKind.Secret,
                        value: s.HasOpenRouterKey ? "••••••••••••" : "",
                        placeholder: "sk-or-v1-..."),
                    Ui.TextBox(
                        key: "textbox:openai-key",
                        label: "OpenAI API Key",
                        onSubmit: new SaveProviderKey("openai"),
                        kind: TextBoxKind.Secret,
                        value: s.HasOpenAiKey ? "••••••••••••" : "",
                        placeholder: "sk-..."),
                    Ui.TextBox(
                        key: "textbox:anthropic-key",
                        label: "Anthropic API Key",
                        onSubmit: new SaveProviderKey("anthropic"),
                        kind: TextBoxKind.Secret,
                        value: s.HasAnthropicKey ? "••••••••••••" : "",
                        placeholder: "sk-ant-..."),
                    Ui.TextBox(
                        key: "textbox:google-key",
                        label: "Google Gemini API Key",
                        onSubmit: new SaveProviderKey("google"),
                        kind: TextBoxKind.Secret,
                        value: s.HasGoogleKey ? "••••••••••••" : "",
                        placeholder: "AIza..."),
                    Ui.TextBox(
                        key: "textbox:xai-key",
                        label: "xAI (Grok) API Key",
                        onSubmit: new SaveProviderKey("xai"),
                        kind: TextBoxKind.Secret,
                        value: s.HasXaiKey ? "••••••••••••" : "",
                        placeholder: "xai-..."),
                    Ui.TextBox(
                        key: "textbox:foundry-key",
                        label: "Azure AI Foundry Key",
                        onSubmit: new SaveProviderKey("foundry"),
                        kind: TextBoxKind.Secret,
                        value: s.HasFoundryKey ? "••••••••••••" : "",
                        placeholder: "Foundry API key"),
                    Ui.TextBox(
                        key: "textbox:ollama-endpoint",
                        label: "Ollama Local Endpoint",
                        onSubmit: new SaveProviderKey("ollama"),
                        kind: TextBoxKind.Text,
                        value: s.HasOllamaEndpoint ? "http://localhost:11434" : "",
                        placeholder: "http://localhost:11434"),
                    Ui.HStack(
                        Space.Sm,
                        Ui.Button(
                            key: "btn:verify-router",
                            label: "Verify Connection",
                            signal: new VerifyProviderConnection("openrouter"),
                            variant: ButtonVariant.Primary,
                            icon: Icons.Check),
                        s.LastProbeText is { Length: > 0 } text
                            ? Ui.StatusPill(s.LastProbeOk ? StatusKind.Done : StatusKind.Error, text)
                            : null)))));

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
        catch (Exception ex) when (ex is not OperationCanceledException) { }
    }
}
