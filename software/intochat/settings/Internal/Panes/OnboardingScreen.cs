using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Manifests;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Software.Settings.Contracts;
using IntoChat.Telemetry;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Settings.Internal.Panes;

[GenerateSerializer, Alias("settings.onboarding-state")]
internal sealed record OnboardingState(
    [property: Id(0)] bool Completed = false,
    [property: Id(1)] string HardwareSummary = "Probing hardware…",
    [property: Id(2)] string RecommendedModelId = "",
    [property: Id(3)] string SelectedModelId = "",
    [property: Id(4)] string[]? DetectedExternalModels = null,
    [property: Id(5)] bool IsStarting = false,
    [property: Id(6)] string? StatusMessage = null)
{
    public OnboardingState()
        : this(false, "Probing hardware…", "", "", null, false, null) { }
}

[Signal("onboarding.select-model")]
public sealed record SelectOnboardingModel(string Value = "") : Signal;

[Signal("onboarding.start-local")]
public sealed record StartLocalOnboarding(string? ModelId = null) : Signal;

[Signal("onboarding.use-detected")]
public sealed record UseDetectedLocalModel(string? ModelId = null) : Signal;

[Signal("onboarding.open-cloud")]
public sealed record OpenCloudOnboarding() : Signal;

[GrainType("app.onboarding")]
[Screen("app.onboarding", Title = "Welcome to IntoChat", Icon = "sparkles", Category = "System", Role = WindowRole.Sheet, Width = 680, Height = 540)]
internal sealed class OnboardingScreen(
    [PersistentState("onboarding", "brain-state")] IPersistentState<OnboardingState> state)
    : Screen<OnboardingState>(state), IOnboardingScreen
{
    private static readonly ComboBoxOption[] CuratedModelOptions =
        OfficialModelCatalog.CuratedDownloads
            .Select(static m =>
            {
                var bytes = m.Artifacts.Sum(static a => Math.Max(0L, a.Bytes));
                var sizeLabel = bytes >= 1024L * 1024L * 1024L
                    ? $"{bytes / (1024d * 1024d * 1024d):0.#} GB"
                    : $"{Math.Max(1d, bytes / (1024d * 1024d)):0} MB";
                return new ComboBoxOption(m.Id.Value, $"{m.DisplayName} ({sizeLabel})");
            })
            .ToArray();

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<OnboardingScreen>(
        "onboarding",
        "1.0.0",
        description: "Neuron-first Day-0 onboarding screen for selecting private local AI, existing local runtimes, or cloud BYOK.",
        operations:
        [
            new("start-local", "Download and activate the selected private local AI model."),
            new("use-detected", "Bind an already-installed Ollama, LM Studio, or Foundry Local model."),
            new("open-cloud", "Open PIN-Vault to connect a cloud AI provider."),
        ]);

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        await HydrateFromRuntimeAsync(cancellationToken);
    }

    protected override View Render(OnboardingState s)
    {
        var selectedModelId = !string.IsNullOrWhiteSpace(s.SelectedModelId)
            ? s.SelectedModelId
            : !string.IsNullOrWhiteSpace(s.RecommendedModelId)
                ? s.RecommendedModelId
                : OfficialModelCatalog.CuratedDownloads.FirstOrDefault()?.Id.Value ?? string.Empty;

        var detected = s.DetectedExternalModels ?? [];
        var children = new List<Node>
        {
            Layout.HStack(
                Space.Sm,
                new Heading("Welcome to IntoChat", 2),
                new StatusPill(
                    s.Completed ? StatusKind.Done : s.IsStarting ? StatusKind.Working : StatusKind.Idle,
                    s.Completed ? "Ready" : s.IsStarting ? "Starting…" : "Setup Needed")),
            new Text(s.HardwareSummary),
            Layout.Panel(
                "Start Private Local AI (Free · On-Device)",
                Layout.VStack(
                    Space.Sm,
                    new Text("Download a verified on-device model matched to your hardware. You can switch models anytime."),
                    new Select(
                        "select:onboarding-model",
                        "Model",
                        selectedModelId,
                        CuratedModelOptions,
                        Sends(new SelectOnboardingModel())),
                    new Button(
                        "btn:onboarding-start-local",
                        "Start Private Local AI",
                        Variant: ButtonVariant.Primary).Sends(new StartLocalOnboarding(selectedModelId)))),
        };

        if (detected.Length > 0)
        {
            var firstDetected = detected[0];
            children.Add(
                Layout.Panel(
                    "Use Existing Local Models (0 MB · Instant)",
                    Layout.VStack(
                        Space.Sm,
                        new Text($"Detected {detected.Length} local model(s): {string.Join(", ", detected.Take(3))}"),
                        new Button(
                            "btn:onboarding-use-detected",
                            "Use Existing Local Models (0 MB · Instant)",
                            Variant: ButtonVariant.Secondary).Sends(new UseDetectedLocalModel(firstDetected)))));
        }

        children.Add(
            Layout.Panel(
                "Connect Cloud / BYOK",
                Layout.VStack(
                    Space.Sm,
                    new Text("Connect OpenAI, Anthropic, Google, or OpenRouter via PIN-Vault and skip local downloads."),
                    new Button(
                        "btn:onboarding-open-cloud",
                        "Connect Cloud / BYOK",
                        Variant: ButtonVariant.Secondary).Sends(new OpenCloudOnboarding()))));

        if (!string.IsNullOrWhiteSpace(s.StatusMessage))
        {
            children.Add(new StatusPill(s.Completed ? StatusKind.Done : StatusKind.Idle, s.StatusMessage));
        }

        return new View(
            "Welcome to IntoChat",
            Layout.VStack(Space.Md, [.. children]));
    }

    [On]
    public Task On(SelectOnboardingModel msg)
    {
        var value = (msg.Value ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return Task.CompletedTask;
        }

        return Show(State with { SelectedModelId = value });
    }

    [On]
    public async Task On(StartLocalOnboarding msg)
    {
        var selected = !string.IsNullOrWhiteSpace(msg.ModelId)
            ? msg.ModelId.Trim()
            : !string.IsNullOrWhiteSpace(State.SelectedModelId)
                ? State.SelectedModelId.Trim()
                : !string.IsNullOrWhiteSpace(State.RecommendedModelId)
                    ? State.RecommendedModelId.Trim()
                    : OfficialModelCatalog.CuratedDownloads.FirstOrDefault()?.Id.Value ?? string.Empty;

        if (IsAttached && selected.Length > 0)
        {
            try
            {
                await ResolveContract<IModelProvisioner>(new NeuronId(Id.Brain, IModelProvisioner.TypeName, IModelProvisioner.DefaultKey))
                    .EnsureInstalledAsync(new ModelId(selected), promoteRoleWhenReady: true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        IntoChatTelemetry.OnboardingPathSelected.Add(1, new KeyValuePair<string, object?>("path", "local_download"));
        IntoChatTelemetry.OnboardingCompleted.Add(1, new KeyValuePair<string, object?>("path", "local_download"));
        await MarkUserSettingsOnboardingCompletedAsync();

        await Show(State with
        {
            SelectedModelId = selected,
            IsStarting = true,
            Completed = true,
            StatusMessage = selected.Length > 0
                ? $"Starting private local AI ({selected})…"
                : "Starting private local AI…",
        });
    }

    [On]
    public async Task On(UseDetectedLocalModel msg)
    {
        var modelId = !string.IsNullOrWhiteSpace(msg.ModelId)
            ? msg.ModelId.Trim()
            : State.DetectedExternalModels?.FirstOrDefault() ?? string.Empty;

        if (IsAttached && modelId.Length > 0)
        {
            try
            {
                var registry = ResolveContract<IModelRegistry>(new NeuronId(Id.Brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey));
                await registry.BindRoleAsync(ModelRole.Medium, new ModelId(modelId));
                await registry.SelectRouterModelAsync(modelId);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        IntoChatTelemetry.OnboardingPathSelected.Add(1, new KeyValuePair<string, object?>("path", "existing_runtime"));
        IntoChatTelemetry.OnboardingCompleted.Add(1, new KeyValuePair<string, object?>("path", "existing_runtime"));
        await MarkUserSettingsOnboardingCompletedAsync();

        await Show(State with
        {
            SelectedModelId = modelId,
            IsStarting = false,
            Completed = true,
            StatusMessage = modelId.Length > 0
                ? $"Using existing local model ({modelId})."
                : "Using existing local runtime.",
        });
    }

    [On]
    public async Task On(OpenCloudOnboarding msg)
    {
        _ = msg;

        if (IsAttached)
        {
            try
            {
                await ResolveContract<ISecureVaultWindowScreen>(new NeuronId(Id.Brain, "app.vault-prompt", "default"))
                    .Dispatch(ScreenCommands.Sends(new OpenVaultPromptSignal(Section: "settings/vault")));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        IntoChatTelemetry.OnboardingPathSelected.Add(1, new KeyValuePair<string, object?>("path", "cloud_byok"));
        IntoChatTelemetry.OnboardingCompleted.Add(1, new KeyValuePair<string, object?>("path", "cloud_byok"));
        await MarkUserSettingsOnboardingCompletedAsync();

        await Show(State with
        {
            IsStarting = false,
            Completed = true,
            StatusMessage = "Opened PIN-Vault for Cloud / BYOK setup.",
        });
    }

    private async Task MarkUserSettingsOnboardingCompletedAsync()
    {
        if (!IsAttached)
        {
            return;
        }

        try
        {
            await ResolveContract<IUserSettings>(new NeuronId(Id.Brain, "os.settings", IUserSettings.DefaultKey))
                .SetOnboardingCompleted(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }
    }

    private async Task HydrateFromRuntimeAsync(CancellationToken ct)
    {
        if (!IsAttached)
        {
            return;
        }

        var next = State;
        try
        {
            var hw = await ResolveContract<IModelProvisioner>(new NeuronId(Id.Brain, IModelProvisioner.TypeName, IModelProvisioner.DefaultKey))
                .ProbeHardwareAsync(ct);
            var ramGb = Math.Round(hw.RamBytes / (1024d * 1024d * 1024d), 1);
            var accels = hw.Accelerators is { Length: > 0 } ? string.Join(", ", hw.Accelerators) : "Cpu";
            var recommended = RecommendForHardware(hw);
            next = next with
            {
                HardwareSummary = $"{ramGb:0.#} GB RAM · {accels} · Tier {hw.RecommendedTier}",
                RecommendedModelId = recommended,
                SelectedModelId = string.IsNullOrWhiteSpace(next.SelectedModelId) ? recommended : next.SelectedModelId,
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }

        try
        {
            var snap = await ResolveContract<IModelRegistry>(new NeuronId(Id.Brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey))
                .ReadRouterAsync(ct);
            var detected = (snap.LocalRuntimes ?? [])
                .Where(static r => r.IsAvailable && r.Models is { Length: > 0 })
                .SelectMany(static r => r.Models.Select(static m => string.IsNullOrWhiteSpace(m.ModelId) ? m.DisplayName : m.ModelId))
                .Where(static id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            next = next with { DetectedExternalModels = detected };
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

    internal static string RecommendForHardware(HardwareCapabilityProfile hw)
    {
        var memoryBudget = Math.Max(hw.VramBytes, hw.RamBytes / 2);
        var fitting = OfficialModelCatalog.CuratedDownloads
            .Where(m => m.MinVramOrUnifiedBytes <= memoryBudget)
            .OrderByDescending(static m => m.MinVramOrUnifiedBytes)
            .FirstOrDefault();

        return fitting?.Id.Value
            ?? OfficialModelCatalog.CuratedDownloads.FirstOrDefault()?.Id.Value
            ?? string.Empty;
    }
}
