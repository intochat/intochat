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
            services?.GetService<ICredentialResolver>(),
            services?.GetService<IEnumerable<ILocalRuntime>>());
    }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<OnboardingScreen>(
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
        return new AppShellNode(
            "onboarding-shell",
            Sidebar: null,
            Body: body,
            Toolbar: null,
            Inspector: null,
            AutomationName: "IntoChat Setup",
            PaneToggles: false);
    }

    private static Node RenderIntelligenceStep(OnboardingState state) => VStack(
        Space.Md,
        new Heading("Choose your Intelligence", 1, "Pick how Ino thinks. You can change or combine providers anytime in Settings."),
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
            new OnboardingSelectIntelligence(IntelligenceMode.IntoChatCloud)));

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
            items.Add((Field("Server URL", FieldKind.Text, key: "onboarding-private-url") with { Value = state.PrivateServerUrl })
                .SendsOnChange(new OnboardingSetPrivateServer()));
        }

        items.Add(HStack(
            Space.Sm,
            Kit.Button("Back", new OnboardingStepBack(), ButtonVariant.Ghost, key: "onboarding-back"),
            Kit.Button("Open Workspace", new OnboardingComplete(), ButtonVariant.Primary, key: "onboarding-finish")));

        return VStack(
            Space.Md,
            new Heading("Where your Brain lives", 1, "Keep everything on this device, pair your own hardware over Mesh, or sync with IntoChat Cloud."),
            VStack(Space.Md, [.. items]));
    }

    private static Node ChoiceCard(string key, string title, string description, bool selected, DigitalBrain.Signal action) =>
        new Card(
            title,
            description,
            [],
            Footer: Kit.Button(
                selected ? "Selected" : "Select",
                action,
                selected ? ButtonVariant.Primary : ButtonVariant.Ghost,
                key: key,
                small: true));

    private static AiProvider ParseProvider(string providerId) => providerId.ToLowerInvariant() switch
    {
        "claude-cli" => AiProvider.ClaudeCli,
        "codex-cli" => AiProvider.CodexCli,
        "antigravity" => AiProvider.Antigravity,
        _ => AiProvider.OpenRouter,
    };
}
