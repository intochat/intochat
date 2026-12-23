using IntoChat.Access;
using IntoChat.Apps;
using IntoChat.Host.Devices;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.Devices;
using Microsoft.Extensions.DependencyInjection;
using static IntoChat.UI.Kit;

namespace IntoChat.Modules.AI.Onboarding;

[Neuron("app.onboarding"), OwnerSurface]
[Screen("app.onboarding", Title = "Setup", Icon = "sparkles", Category = "System")]
public sealed class OnboardingScreen : WorkbenchScreenBase<OnboardingState>
{
    public const string AppName = "onboarding";
    private readonly IServiceProvider? _services;
    private readonly SubscriptionOnboardingProbe _probe;

    [ActivatorUtilitiesConstructor]
    public OnboardingScreen(IServiceProvider? services = null)
    {
        _services = services;
        _probe = new SubscriptionOnboardingProbe(
            services?.GetService<IHardwareProbe>(),
            services?.GetService<IAiCredentials>(),
            services?.GetService<IEnumerable<ILocalRuntime>>());
    }

    public static AppBundle Bundle => AppBundle.FromScreen<OnboardingScreen>(
        AppName,
        "1.0.0",
        description: "Configure intelligence providers, local models, and personal mesh or cloud sync.",
        operations:
        [
            new("open", "Open first-run setup for AI providers, local models, and sync topology."),
            new("complete", "Save selected intelligence and sync topology."),
        ]);

    public new OnboardingState State => base.State;

    public View Render() => PreviewView(State);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        if (State.Completed) { return; }

        var probed = await _probe.ProbeAsync(cancellationToken);
        var detected = probed.Subscriptions.Where(static s => s.Detected).ToArray();
        var canRunLocal = !string.Equals(probed.Hardware.RecommendedFit, "Incompatible", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(probed.Hardware.ReadinessTier, "Unsupported", StringComparison.OrdinalIgnoreCase);
        var defaultMode = detected.Length > 0
            ? IntelligenceMode.ByoCliOrKey
            : (canRunLocal ? IntelligenceMode.LocalModel : IntelligenceMode.IntoChatCloud);

        await Show(State with
        {
            Intelligence = defaultMode,
            SelectedProvider = detected.Length > 0 ? ParseProvider(detected[0].ProviderId) : AiProvider.Ollama,
            LocalModelId = probed.Hardware.RecommendedModelId,
            HardwareSummary = probed.Hardware.Summary,
            CanRunLocal = canRunLocal,
            DetectedClisSummary = detected.Length > 0
                ? string.Join(", ", detected.Select(static s => s.DisplayName))
                : "Claude CLI, Codex CLI, Antigravity, or OpenRouter",
        });
    }

    [On]
    public Task SelectIntelligence(OnboardingSelectIntelligence request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(State with
        {
            Intelligence = request.Mode,
            SelectedProvider = request.Provider ?? State.SelectedProvider,
            LocalModelId = request.LocalModelId ?? State.LocalModelId,
            Step = 1,
        });
    }

    [On]
    public Task SelectSync(OnboardingSelectSync request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(State with { Sync = request.Mode });
    }

    [On]
    public Task SetPrivateServer(OnboardingSetPrivateServer request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(State with { PrivateServerUrl = request.Value.Trim() });
    }

    [On]
    public Task StepBack(OnboardingStepBack _)
        => Show(State with { Step = 0 });

    [On]
    public async Task Complete(OnboardingComplete _)
    {
        if (State.Intelligence == IntelligenceMode.LocalModel
            && !string.IsNullOrWhiteSpace(State.LocalModelId)
            && _services?.GetService<IDevice>() is { } device)
        {
            await device.Install(new ModelId(State.LocalModelId));
        }

        if (_services?.GetService<DigitalBrain.IBrain>() is { } brain)
        {
            await brain.SendAsync(new OnboardingCompleted(
                State.Intelligence,
                State.SelectedProvider,
                State.LocalModelId,
                State.Sync,
                State.PrivateServerUrl));
        }

        await Show(State with { Completed = true });
    }

    protected override Node RenderNode(OnboardingState state)
    {
        var body = state.Step == 0 ? RenderIntelligenceStep(state) : RenderSyncStep(state);
        return AppShell(
            "onboarding-shell",
            sidebar: null,
            body: body,
            toolbar: null,
            inspector: null,
            automationName: "IntoChat Setup",
            paneToggles: false);
    }

    private static Node RenderIntelligenceStep(OnboardingState state) => WorkbenchPage(
        key: "onboarding-step-intelligence",
        title: "Choose your Intelligence",
        subtitle: "Pick how Ino thinks. You can change or combine providers anytime in Settings.",
        stage: VStack(
            Space.Md,
            ChoiceCard(
                "onboarding-intel-byo",
                "Subscriptions & API Keys (BYO)",
                $"Detected: {state.DetectedClisSummary}",
                state.Intelligence == IntelligenceMode.ByoCliOrKey,
                new OnboardingSelectIntelligence(IntelligenceMode.ByoCliOrKey, state.SelectedProvider)),
            ChoiceCard(
                "onboarding-intel-local",
                "Local Models (On-Device)",
                $"Run privately on your hardware ({state.HardwareSummary}).",
                state.Intelligence == IntelligenceMode.LocalModel,
                new OnboardingSelectIntelligence(IntelligenceMode.LocalModel, AiProvider.Ollama, state.LocalModelId)),
            ChoiceCard(
                "onboarding-intel-cloud",
                "IntoChat Cloud",
                "Managed high-speed compute with zero local setup.",
                state.Intelligence == IntelligenceMode.IntoChatCloud,
                new OnboardingSelectIntelligence(IntelligenceMode.IntoChatCloud))).ToNode());

    private static Node RenderSyncStep(OnboardingState state)
    {
        var items = new List<Node>
        {
            ChoiceCard(
                "onboarding-sync-local",
                "This Device Only",
                "Private local Postgres and RelateDB memory on this machine.",
                state.Sync == SyncTopologyMode.LocalOnly,
                new OnboardingSelectSync(SyncTopologyMode.LocalOnly)),
            ChoiceCard(
                "onboarding-sync-mesh",
                "Personal Mesh (Your Devices)",
                "Pair your PC, laptop, and phone directly over encrypted P2P Mesh.",
                state.Sync == SyncTopologyMode.PersonalMesh,
                new OnboardingSelectSync(SyncTopologyMode.PersonalMesh)),
            ChoiceCard(
                "onboarding-sync-private",
                "Private Infrastructure",
                "Connect to your own self-hosted server or DGX Spark box.",
                state.Sync == SyncTopologyMode.PrivateInfra,
                new OnboardingSelectSync(SyncTopologyMode.PrivateInfra)),
            ChoiceCard(
                "onboarding-sync-cloud",
                "IntoChat Cloud Sync",
                "End-to-end encrypted multi-device sync via IntoChat Cloud.",
                state.Sync == SyncTopologyMode.IntoChatCloud,
                new OnboardingSelectSync(SyncTopologyMode.IntoChatCloud)),
        };

        if (state.Sync == SyncTopologyMode.PrivateInfra)
        {
            items.Add(TextField("Server URL")
                .Key("onboarding-private-url")
                .Value(state.PrivateServerUrl)
                .SendsOnChange(new OnboardingSetPrivateServer())
                .ToNode());
        }

        items.Add(HStack(
            Space.Sm,
            GhostButton("Back").Key("onboarding-back").Sends(new OnboardingStepBack()).ToNode(),
            PrimaryButton("Open Workspace").Key("onboarding-finish").Sends(new OnboardingComplete()).ToNode()).ToNode());

        return WorkbenchPage(
            key: "onboarding-step-sync",
            title: "Where your Brain lives",
            subtitle: "Keep everything on this device, pair your own hardware over Mesh, or sync with IntoChat Cloud.",
            stage: VStack(Space.Md, [.. items]).ToNode());
    }

    private static Node ChoiceCard(string key, string title, string description, bool selected, DigitalBrain.Signal action) =>
        new Card(
            title,
            description,
            new List<Node>(),
            Footer: (selected ? PrimaryButton("Selected") : GhostButton("Select"))
                .Key(key)
                .Small()
                .Sends(action)
                .ToNode())
        {
            Style = OsMixStyles.Card().Build(),
        };

    private static AiProvider ParseProvider(string providerId) => providerId.ToLowerInvariant() switch
    {
        "claude-cli" => AiProvider.ClaudeCli,
        "codex-cli" => AiProvider.CodexCli,
        "antigravity" => AiProvider.Antigravity,
        _ => AiProvider.OpenRouter,
    };
}
