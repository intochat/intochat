using IntoChat.Invocation;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Manifests;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Storage.Confinement;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Software.Settings.Contracts;
using IntoChat.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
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
    [property: Id(6)] string? StatusMessage = null,
    [property: Id(7)] int CurrentStep = 1,
    [property: Id(8)] string MascotId = "ino",
    [property: Id(9)] string CompanionName = "Ino",
    [property: Id(10)] string OwnerName = "Owner",
    [property: Id(11)] string IntelligenceMode = "local",
    [property: Id(12)] bool CustomizeModelsExpanded = false,
    [property: Id(13)] bool ShowFloatingCompanion = true,
    [property: Id(14)] bool AgreementsRejected = false,
    [property: Id(15)] string FileAccessScope = "full-local",
    [property: Id(16)] string[]? SelectedFolders = null)
{
    public OnboardingState()
        : this(false, "Probing hardware…", "", "", null, false, null, 1, "ino", "Ino", "Owner", "local", false, true, false, "full-local", null) { }
}

[Signal("onboarding.select-model")]
public sealed record SelectOnboardingModel(string Value = "") : Signal;

[Signal("onboarding.start-local")]
public sealed record StartLocalOnboarding(string? ModelId = null) : Signal;

[Signal("onboarding.use-detected")]
public sealed record UseDetectedLocalModel(string? ModelId = null) : Signal;

[Signal("onboarding.open-cloud")]
public sealed record OpenCloudOnboarding() : Signal;

[Signal("onboarding.go-step")]
public sealed record OnboardingGoStep(int Step = 1) : Signal;

[Signal("onboarding.step-mascot")]
public sealed record OnboardingStepMascot(int Delta = 1) : Signal;

[Signal("onboarding.select-mascot")]
public sealed record OnboardingSelectMascot(string MascotId = "ino") : Signal;

[Signal("onboarding.set-companion-name")]
public sealed record OnboardingSetCompanionName(string? Value = null) : Signal;

[Signal("onboarding.set-owner-name")]
public sealed record OnboardingSetOwnerName(string? Value = null) : Signal;

[Signal("onboarding.select-mode")]
public sealed record OnboardingSelectMode(string Value = "local") : Signal;

[Signal("onboarding.toggle-customize-models")]
public sealed record OnboardingToggleCustomizeModels() : Signal;

[Signal("onboarding.toggle-floating-companion")]
public sealed record OnboardingToggleFloatingCompanion() : Signal;

[Signal("onboarding.reject-agreements")]
public sealed record OnboardingRejectAgreements() : Signal;

[Signal("onboarding.set-file-access")]
public sealed record OnboardingSetFileAccessScope(string Value = "full-local") : Signal;

[Signal("onboarding.finish")]
public sealed record OnboardingFinish() : Signal;

[Signal("onboarding.skip")]
public sealed record OnboardingSkip() : Signal;

[GrainType("app.onboarding")]
[Screen("app.onboarding", Title = "Welcome to IntoChat", Icon = "sparkles", Category = "System", Role = WindowRole.Workspace, Width = 1040, Height = 720)]
internal sealed partial class OnboardingScreen(
    [PersistentState("onboarding", "brain-state")] IPersistentState<OnboardingState> state,
    IGrainSignalSink? signalSink = null,
    ILocalFolderLeaseBroker? leaseBroker = null,
    ILogger<OnboardingScreen>? logger = null)
    : Screen<OnboardingState>(state), IOnboardingScreen
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;
    private bool _dirtyEphemeral;

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<OnboardingScreen>(
        "onboarding",
        "2.0.0",
        description: "Full-stage 5-step macOS-style Day-0 Setup Assistant with living mascots, orbital intelligence defaults, local file access, sovereign custody, and pre-installed software showcase with live desktop companion step-out.",
        operations:
        [
            new("start-local", "Download and activate the selected private local AI model."),
            new("use-detected", "Bind an already-installed Ollama, LM Studio, or Foundry Local model."),
            new("open-cloud", "Open PIN-Vault to connect a cloud AI provider."),
            new("finish", "Persist companion identity, model selection, and enter IntoChat."),
        ]);

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        await HydrateFromRuntimeAsync(cancellationToken);
    }

    public override async Task OnDeactivateAsync(DeactivationReason reason, CancellationToken cancellationToken)
    {
        if (_dirtyEphemeral && IsAttached)
        {
            _dirtyEphemeral = false;
            try { await PersistentState.WriteStateAsync(cancellationToken); }
            catch (Exception ex) when (ex is not OperationCanceledException) { LogOnboardingWarning(_logger, "flush ephemeral state on deactivate", ex); }
        }

        await base.OnDeactivateAsync(reason, cancellationToken);
    }

    protected override View Render(OnboardingState s)
        => OnboardingViewBuilder.Build(s);

    [On]
    public async Task On(OnboardingGoStep msg)
    {
        var nextStep = Math.Clamp(msg.Step, 1, 5);
        if (nextStep == 5 && State.CurrentStep != 5)
        {
            await SyncCompanionPreviewAsync(State.MascotId, State.ShowFloatingCompanion);
        }
        else if (State.CurrentStep == 5 && nextStep < 5)
        {
            await SyncCompanionPreviewAsync(State.MascotId, enabled: false);
        }

        _dirtyEphemeral = false;
        await Show(State with { CurrentStep = nextStep });
    }

    [On]
    public async Task On(OnboardingStepMascot msg)
    {
        var currentMascot = MascotCatalog.Find(State.MascotId);
        var nextMascot = MascotCatalog.Step(State.MascotId, msg.Delta == 0 ? 1 : msg.Delta);
        var nextName = string.IsNullOrWhiteSpace(State.CompanionName)
            || string.Equals(State.CompanionName.Trim(), currentMascot.DefaultName, StringComparison.OrdinalIgnoreCase)
            ? nextMascot.DefaultName
            : State.CompanionName;
        if (State.CurrentStep == 5 && State.ShowFloatingCompanion)
        {
            await SyncCompanionPreviewAsync(nextMascot.Id, enabled: true);
        }

        _dirtyEphemeral = false;
        await Show(State with { MascotId = nextMascot.Id, CompanionName = nextName });
    }

    [On]
    public async Task On(OnboardingSelectMascot msg)
    {
        var currentMascot = MascotCatalog.Find(State.MascotId);
        var nextMascot = MascotCatalog.Find(msg.MascotId);
        var nextName = string.IsNullOrWhiteSpace(State.CompanionName)
            || string.Equals(State.CompanionName.Trim(), currentMascot.DefaultName, StringComparison.OrdinalIgnoreCase)
            ? nextMascot.DefaultName
            : State.CompanionName;
        if (State.CurrentStep == 5 && State.ShowFloatingCompanion)
        {
            await SyncCompanionPreviewAsync(nextMascot.Id, enabled: true);
        }

        _dirtyEphemeral = false;
        await Show(State with { MascotId = nextMascot.Id, CompanionName = nextName });
    }

    [On]
    public Task On(OnboardingSetCompanionName msg)
    {
        _dirtyEphemeral = true;
        return ShowEphemeral(State with { CompanionName = msg.Value ?? string.Empty });
    }

    [On]
    public Task On(OnboardingSetOwnerName msg)
    {
        _dirtyEphemeral = true;
        return ShowEphemeral(State with { OwnerName = msg.Value ?? string.Empty });
    }

    [On]
    public Task On(OnboardingSelectMode msg)
        => Show(State with { IntelligenceMode = string.IsNullOrWhiteSpace(msg.Value) ? "local" : msg.Value.Trim().ToLowerInvariant() });

    [On]
    public Task On(OnboardingToggleCustomizeModels _)
        => Show(State with { CustomizeModelsExpanded = !State.CustomizeModelsExpanded });

    [On]
    public async Task On(OnboardingToggleFloatingCompanion _)
    {
        var nextEnabled = !State.ShowFloatingCompanion;
        await SyncCompanionPreviewAsync(State.MascotId, nextEnabled);
        _dirtyEphemeral = false;
        await Show(State with { ShowFloatingCompanion = nextEnabled });
    }

    [On]
    public async Task On(OnboardingRejectAgreements _)
    {
        await SyncCompanionPreviewAsync(State.MascotId, State.ShowFloatingCompanion);
        _dirtyEphemeral = false;
        await Show(State with { AgreementsRejected = true, CurrentStep = 5 });
    }

    [On]
    public async Task On(OnboardingSetFileAccessScope msg)
    {
        var normalized = string.Equals(msg.Value?.Trim(), "selected-folders", StringComparison.OrdinalIgnoreCase)
            ? "selected-folders"
            : "full-local";
        var scope = normalized == "selected-folders" ? LocalAccessScope.SelectedFolders : LocalAccessScope.FullLocal;
        if (IsAttached && leaseBroker is not null)
        {
            try { await leaseBroker.SetScopeAsync(Id.Brain, scope); }
            catch (Exception ex) when (ex is not OperationCanceledException) { LogOnboardingWarning(_logger, "set local file access scope", ex); }
        }

        await Show(State with { FileAccessScope = normalized });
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
                LogOnboardingWarning(_logger, "start local model provisioning", ex);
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
                LogOnboardingWarning(_logger, "start local model provisioning", ex);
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
                LogOnboardingWarning(_logger, "start local model provisioning", ex);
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

    [On]
    public async Task On(OnboardingFinish _)
    {
        var mascot = MascotCatalog.Find(State.MascotId);
        var companionName = string.IsNullOrWhiteSpace(State.CompanionName) ? mascot.DefaultName : State.CompanionName.Trim();
        var ownerName = string.IsNullOrWhiteSpace(State.OwnerName) ? "Owner" : State.OwnerName.Trim();

        await PersistIdentityAndCompanionAsync(mascot.Id, companionName, ownerName, State.ShowFloatingCompanion);
        await MarkUserSettingsOnboardingCompletedAsync();
        await PublishOnboardingCompleteAsync();

        IntoChatTelemetry.OnboardingCompleted.Add(1, new KeyValuePair<string, object?>("path", "wizard_finish"));
        await Show(State with
        {
            Completed = true,
            StatusMessage = $"{companionName} is ready.",
        });
    }

    [On]
    public async Task On(OnboardingSkip _)
    {
        await MarkUserSettingsOnboardingCompletedAsync();
        await PublishOnboardingCompleteAsync();
        await Show(State with { Completed = true, StatusMessage = "Onboarding skipped." });
    }

    private async Task SyncCompanionPreviewAsync(string mascotId, bool enabled)
    {
        if (!IsAttached)
        {
            return;
        }

        try
        {
            var companion = ResolveContract<ICompanion>(new NeuronId(Id.Brain, "os.companion", ICompanion.DefaultKey));
            await companion.SelectMascot(mascotId);
            await companion.SetEnabled(enabled);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogOnboardingWarning(_logger, "sync companion preview state", ex);
        }
    }

    private async Task PersistIdentityAndCompanionAsync(string mascotId, string companionName, string ownerName, bool orbEnabled)
    {
        if (!IsAttached) { return; }
        try
        {
            var settings = ResolveContract<IUserSettings>(new NeuronId(Id.Brain, "os.settings", IUserSettings.DefaultKey));
            await settings.Patch(new PreferencesPatch(DisplayName: ownerName, AssistantName: companionName));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogOnboardingWarning(_logger, "persist owner and companion names", ex);
        }

        await SyncCompanionPreviewAsync(mascotId, orbEnabled);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "OnboardingScreen failed to {Operation}.")]
    private static partial void LogOnboardingWarning(ILogger logger, string operation, Exception ex);

    private async Task PublishOnboardingCompleteAsync()
    {
        var sink = signalSink ?? Services?.GetService<IGrainSignalSink>();
        if (sink is null) { return; }
        try
        {
            await sink.PublishAsync(
                new NeuronId(Id.Brain, "app.onboarding", "default"),
                new WindowOpenRequested("onboarding:complete", null, PopOut: false),
                ephemeral: true,
                CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }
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
