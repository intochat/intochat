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
    // Ids 11 to 14 are retired (previously IntelligenceMode, CustomizeModelsExpanded, ShowFloatingCompanion, AgreementsRejected). Never reuse them.
    [property: Id(15)] string FileAccessScope = "full-local",
    [property: Id(16)] string[]? SelectedFolders = null,
    [property: Id(17)] string? ErrorMessage = null,
    [property: Id(18)] string? ActiveSetupPath = null,
    [property: Id(19)] bool HardwareProbeFailed = false,
    [property: Id(20)] string SparkEndpointUrl = "",
    [property: Id(21)] string? UnsavedFileAccessScope = null)
{
    internal const int LastStep = 3;
    internal const string FullLocalScope = "full-local";
    internal const string SelectedFoldersScope = "selected-folders";
    internal const string UnknownScope = "";

    public OnboardingState()
        : this(false, "Probing hardware…", "", "", null, false, null, 1, "ino", "Ino", "Owner", "full-local", null, null, null, false, "") { }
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

[Signal("onboarding.set-companion-name")]
public sealed record OnboardingSetCompanionName(string? Value = null) : Signal;

[Signal("onboarding.set-owner-name")]
public sealed record OnboardingSetOwnerName(string? Value = null) : Signal;

[Signal("onboarding.set-file-access")]
public sealed record OnboardingSetFileAccessScope(string Value = "full-local") : Signal;

[Signal("onboarding.finish")]
public sealed record OnboardingFinish() : Signal;

[Signal("onboarding.skip")]
public sealed record OnboardingSkip() : Signal;

[Signal("onboarding.retry-hardware-probe")]
public sealed record RetryHardwareProbe() : Signal;

[Signal("onboarding.retry-setup")]
public sealed record RetryOnboardingSetup() : Signal;

[Signal("onboarding.cloud-provider-saved")]
public sealed record CloudProviderSavedSignal(string ProviderId = "", string SecretName = "") : Signal;

[Signal("onboarding.dismiss-error")]
public sealed record DismissOnboardingError() : Signal;

[Signal("onboarding.connect-spark")]
public sealed record ConnectSparkOnboarding(string Value = "") : Signal;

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
        description: "Three steps to set up IntoChat: names, where answers come from, and which files it may open.",
        operations:
        [
            new("start-local", "Download a model to this computer."),
            new("use-detected", "Use a model that is already on this computer."),
            new("open-cloud", "Add a key for a cloud provider."),
            new("finish", "Save your choices and open chat."),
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
        _dirtyEphemeral = false;
        var next = State with { CurrentStep = Math.Clamp(msg.Step, 1, OnboardingState.LastStep), ErrorMessage = null };
        await Show(next.CurrentStep == OnboardingState.LastStep ? await ReadFileAccessAsync(next, CancellationToken.None) : next);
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
    public async Task On(OnboardingSetFileAccessScope msg)
    {
        var scope = string.Equals(msg.Value?.Trim(), OnboardingState.SelectedFoldersScope, StringComparison.OrdinalIgnoreCase)
            ? LocalAccessScope.SelectedFolders
            : LocalAccessScope.FullLocal;
        string? error = null;
        string? unsaved = null;
        try
        {
            await RequireLeaseBroker().SetScopeAsync(Id.Brain, scope);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogOnboardingWarning(_logger, "set local file access scope", ex);
            error = $"Could not save the file access setting. {ex.Message}";
            unsaved = scope == LocalAccessScope.SelectedFolders ? OnboardingState.SelectedFoldersScope : OnboardingState.FullLocalScope;
        }

        await Show(await ReadFileAccessAsync(State with { ErrorMessage = error, UnsavedFileAccessScope = unsaved }, CancellationToken.None));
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

        if (selected.Length == 0)
        {
            await Show(State with
            {
                IsStarting = false,
                ActiveSetupPath = "local_download",
                ErrorMessage = "Select a local model before starting installation.",
                StatusMessage = null,
            });
            return;
        }

        await Show(State with
        {
            SelectedModelId = selected,
            IsStarting = true,
            ActiveSetupPath = "local_download",
            ErrorMessage = null,
            StatusMessage = $"Starting private local AI ({selected})…",
        });

        try
        {
            if (IsAttached)
            {
                await ResolveContract<IModelProvisioner>(new NeuronId(Id.Brain, IModelProvisioner.TypeName, IModelProvisioner.DefaultKey))
                    .EnsureInstalledAsync(new ModelId(selected), promoteRoleWhenReady: true);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogOnboardingWarning(_logger, "start local model provisioning", ex);
            await Show(State with
            {
                SelectedModelId = selected,
                IsStarting = false,
                ActiveSetupPath = "local_download",
                ErrorMessage = FormatSetupError($"Could not install local model ({selected}).", ex),
                StatusMessage = null,
            });
            return;
        }

        IntoChatTelemetry.OnboardingPathSelected.Add(1, new KeyValuePair<string, object?>("path", "local_download"));

        await Show(State with
        {
            SelectedModelId = selected,
            IsStarting = false,
            ActiveSetupPath = "local_download",
            ErrorMessage = null,
            StatusMessage = $"Private local AI ready ({selected}).",
        });
    }

    [On]
    public async Task On(UseDetectedLocalModel msg)
    {
        var modelId = !string.IsNullOrWhiteSpace(msg.ModelId)
            ? msg.ModelId.Trim()
            : State.DetectedExternalModels?.FirstOrDefault() ?? string.Empty;

        if (modelId.Length == 0)
        {
            await Show(State with
            {
                IsStarting = false,
                ActiveSetupPath = "existing_runtime",
                ErrorMessage = "No detected local model is available to bind.",
                StatusMessage = null,
            });
            return;
        }

        await Show(State with
        {
            SelectedModelId = modelId,
            IsStarting = true,
            ActiveSetupPath = "existing_runtime",
            ErrorMessage = null,
            StatusMessage = $"Binding existing local model ({modelId})…",
        });

        try
        {
            if (IsAttached)
            {
                var registry = ResolveContract<IModelRegistry>(new NeuronId(Id.Brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey));
                await registry.BindRoleAsync(ModelRole.Medium, new ModelId(modelId));
                await registry.SelectRouterModelAsync(modelId);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogOnboardingWarning(_logger, "bind detected local model", ex);
            await Show(State with
            {
                SelectedModelId = modelId,
                IsStarting = false,
                ActiveSetupPath = "existing_runtime",
                ErrorMessage = FormatSetupError($"Could not bind local model ({modelId}).", ex),
                StatusMessage = null,
            });
            return;
        }

        IntoChatTelemetry.OnboardingPathSelected.Add(1, new KeyValuePair<string, object?>("path", "existing_runtime"));

        await Show(State with
        {
            SelectedModelId = modelId,
            IsStarting = false,
            ActiveSetupPath = "existing_runtime",
            ErrorMessage = null,
            StatusMessage = $"Using existing local model ({modelId}).",
        });
    }

    [On]
    public async Task On(ConnectSparkOnboarding msg)
    {
        var url = (msg.Value ?? string.Empty).Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed)
            || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
        {
            await Show(State with
            {
                SparkEndpointUrl = url,
                IsStarting = false,
                ActiveSetupPath = "spark_cluster",
                ErrorMessage = "Enter a valid IntoChat Spark URL (e.g. http://192.168.50.38:8000/v1).",
                StatusMessage = null,
            });
            return;
        }

        await Show(State with
        {
            SparkEndpointUrl = parsed.AbsoluteUri.TrimEnd('/'),
            IsStarting = true,
            ActiveSetupPath = "spark_cluster",
            ErrorMessage = null,
            StatusMessage = $"Connecting IntoChat Spark at {parsed.Host}:{parsed.Port}…",
        });

        try
        {
            if (IsAttached)
            {
                var registry = ResolveContract<IModelRegistry>(new NeuronId(Id.Brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey));
                _ = await registry.SetIntoChatEndpointAsync(parsed.AbsoluteUri.TrimEnd('/'));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogOnboardingWarning(_logger, "connect IntoChat Spark cluster", ex);
            await Show(State with
            {
                SparkEndpointUrl = parsed.AbsoluteUri.TrimEnd('/'),
                IsStarting = false,
                ActiveSetupPath = "spark_cluster",
                ErrorMessage = FormatSetupError($"Could not connect IntoChat Spark ({url}).", ex),
                StatusMessage = null,
            });
            return;
        }

        IntoChatTelemetry.OnboardingPathSelected.Add(1, new KeyValuePair<string, object?>("path", "spark_cluster"));

        await Show(State with
        {
            SparkEndpointUrl = parsed.AbsoluteUri.TrimEnd('/'),
            IsStarting = false,
            ActiveSetupPath = "spark_cluster",
            ErrorMessage = null,
            StatusMessage = $"IntoChat Spark connected ({parsed.Host}:{parsed.Port}).",
        });
    }

    [On]
    public async Task On(OpenCloudOnboarding msg)
    {
        _ = msg;

        IntoChatTelemetry.OnboardingPathSelected.Add(1, new KeyValuePair<string, object?>("path", "cloud_byok"));

        await Show(State with
        {
            IsStarting = false,
            ActiveSetupPath = "cloud_byok",
            ErrorMessage = null,
            StatusMessage = "Save a cloud provider key in PIN-Vault to use its models.",
        });
    }

    [On]
    public async Task On(CloudProviderSavedSignal msg)
    {
        var providerLabel = string.IsNullOrWhiteSpace(msg.ProviderId)
            ? "the cloud provider"
            : msg.ProviderId.Trim();

        IntoChatTelemetry.OnboardingPathSelected.Add(1, new KeyValuePair<string, object?>("path", "cloud_byok"));
        await Show(State with
        {
            IsStarting = false,
            ActiveSetupPath = "cloud_byok",
            ErrorMessage = null,
            StatusMessage = $"Saved the key for {providerLabel}.",
        });
    }

    [On]
    public Task On(RetryHardwareProbe _)
        => HydrateFromRuntimeAsync(CancellationToken.None);

    [On]
    public Task On(RetryOnboardingSetup _)
        => State.ActiveSetupPath switch
        {
            "existing_runtime" => On(new UseDetectedLocalModel(State.SelectedModelId)),
            "local_download" => On(new StartLocalOnboarding(State.SelectedModelId)),
            "spark_cluster" => On(new ConnectSparkOnboarding(State.SparkEndpointUrl)),
            _ => Task.CompletedTask,
        };

    [On]
    public Task On(DismissOnboardingError _)
        => Show(State with { ErrorMessage = null });

    [On]
    public async Task On(OnboardingFinish _)
    {
        // A file access choice is saved when it is made. One that failed is saved here, and setup stays open until it is.
        if (State.UnsavedFileAccessScope is { } unsaved)
        {
            await On(new OnboardingSetFileAccessScope(unsaved));
            if (State.UnsavedFileAccessScope is not null)
            {
                return;
            }
        }

        var mascot = MascotCatalog.Find(State.MascotId);
        var companionName = string.IsNullOrWhiteSpace(State.CompanionName) ? mascot.DefaultName : State.CompanionName.Trim();
        var ownerName = string.IsNullOrWhiteSpace(State.OwnerName) ? "Owner" : State.OwnerName.Trim();

        var saving = "the names";
        try
        {
            if (IsAttached)
            {
                await ResolveContract<IUserSettings>(new NeuronId(Id.Brain, "os.settings", IUserSettings.DefaultKey))
                    .Patch(new PreferencesPatch(DisplayName: ownerName, AssistantName: companionName));
                saving = "the mascot";
                await ResolveContract<ICompanion>(new NeuronId(Id.Brain, "os.companion", ICompanion.DefaultKey))
                    .SelectMascot(mascot.Id);
            }

            saving = "the setup status";
            await MarkUserSettingsOnboardingCompletedAsync();
            await PublishOnboardingCompleteAsync();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogOnboardingWarning(_logger, "finish onboarding", ex);
            await Show(State with { ErrorMessage = FormatSetupError($"Could not save {saving}.", ex) });
            return;
        }

        IntoChatTelemetry.OnboardingCompleted.Add(1, new KeyValuePair<string, object?>("path", "wizard_finish"));
        await Show(State with { Completed = true, ErrorMessage = null });
    }

    [On]
    public async Task On(OnboardingSkip _)
    {
        try
        {
            await MarkUserSettingsOnboardingCompletedAsync();
            await PublishOnboardingCompleteAsync();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogOnboardingWarning(_logger, "skip onboarding", ex);
            // No setup path failed, so the step 2 retry has nothing to repeat; the Skip button is the retry.
            await Show(State with { ActiveSetupPath = null, ErrorMessage = FormatSetupError("Could not skip setup.", ex) });
            return;
        }

        await Show(State with { Completed = true, ErrorMessage = null });
    }

    private ILocalFolderLeaseBroker RequireLeaseBroker()
        => IsAttached && leaseBroker is not null
            ? leaseBroker
            : throw new InvalidOperationException("File access is not available.");

    private async Task<OnboardingState> ReadFileAccessAsync(OnboardingState next, CancellationToken ct)
    {
        try
        {
            var broker = RequireLeaseBroker();
            var selectedOnly = await broker.GetScopeAsync(Id.Brain, ct) == LocalAccessScope.SelectedFolders;
            var scope = selectedOnly ? OnboardingState.SelectedFoldersScope : OnboardingState.FullLocalScope;

            // With every file allowed the broker lists whole drives, which are not folders that a person chose.
            return next with
            {
                FileAccessScope = scope,
                UnsavedFileAccessScope = next.UnsavedFileAccessScope == scope ? null : next.UnsavedFileAccessScope,
                SelectedFolders = selectedOnly ? await broker.ListRootsAsync(Id.Brain, ct) : null,
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogOnboardingWarning(_logger, "read local file access scope", ex);
            return next with
            {
                FileAccessScope = OnboardingState.UnknownScope,
                SelectedFolders = null,
                ErrorMessage = next.ErrorMessage ?? $"Could not read the file access setting. {ex.Message}",
            };
        }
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

        await ResolveContract<IUserSettings>(new NeuronId(Id.Brain, "os.settings", IUserSettings.DefaultKey))
            .SetOnboardingCompleted(true);
    }

    internal const string HardwareProbeFallbackSummary =
        "Hardware detection unavailable. Select a model manually or retry.";

    private async Task HydrateFromRuntimeAsync(CancellationToken ct)
    {
        if (!IsAttached)
        {
            return;
        }

        // Setup had five steps before; a saved step 4 or 5 is the last step now.
        var next = State with { CurrentStep = Math.Clamp(State.CurrentStep, 1, OnboardingState.LastStep) };
        if (next.CurrentStep == OnboardingState.LastStep)
        {
            if (next.FileAccessScope == OnboardingState.UnknownScope)
            {
                // The message of the last failed read goes; this read writes its own.
                next = next with { ErrorMessage = null };
            }

            next = await ReadFileAccessAsync(next, ct);
        }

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
                HardwareProbeFailed = false,
                RecommendedModelId = recommended,
                SelectedModelId = string.IsNullOrWhiteSpace(next.SelectedModelId) ? recommended : next.SelectedModelId,
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogOnboardingWarning(_logger, "probe hardware capabilities", ex);
            next = next with
            {
                HardwareSummary = HardwareProbeFallbackSummary,
                HardwareProbeFailed = true,
            };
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
            LogOnboardingWarning(_logger, "detect local runtimes", ex);
        }

        if (next != State)
        {
            await Show(next);
        }
    }

    private static string FormatSetupError(string prefix, Exception ex)
    {
        var detail = (ex.Message ?? string.Empty).Trim();
        return detail.Length == 0
            ? $"{prefix} Your setup is not complete yet."
            : $"{prefix} {detail} Your setup is not complete yet.";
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
