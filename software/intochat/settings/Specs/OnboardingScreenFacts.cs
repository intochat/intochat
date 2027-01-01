using DigitalBrain;
using IntoChat.Access;
using IntoChat.Neurons;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Manifests;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Settings.Contracts;
using IntoChat.Software.Settings.Internal;
using IntoChat.Software.Settings.Internal.Panes;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Orleans;
using Xunit;

namespace IntoChat.Software.Settings.Specs;

public sealed class OnboardingScreenFacts
{
    [Fact]
    public async Task OnboardingScreen_Step1_Renders_Welcome_Lottie_Mascot_Carousel_And_Name_Inputs()
    {
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
        var view = await screen.Open();
        Assert.NotNull(view);
        var json = view.View.GetRawText();

        Assert.Contains("Welcome to IntoChat", json, StringComparison.Ordinal);
        Assert.Contains("assets/lottie/welcome_intochat.lottie", json, StringComparison.Ordinal);
        Assert.Contains("\"loopMarker\":\"cursor_blink\"", json, StringComparison.Ordinal);
        Assert.Contains("\"adaptThemeColors\":true", json, StringComparison.Ordinal);
        Assert.Contains("assets/lottie/mascots/ino/ino.lottie", json, StringComparison.Ordinal);
        Assert.Contains("textbox:companion-name", json, StringComparison.Ordinal);
        Assert.Contains("textbox:owner-name", json, StringComparison.Ordinal);

        await screen.Dispatch(ScreenCommands.Sends(new OnboardingStepMascot(1)));
        var afterStep = await screen.Open();
        Assert.NotNull(afterStep);
        Assert.Contains("assets/lottie/mascots/sizzy/sizzy.lottie", afterStep.View.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnboardingScreen_Renders_Honest_Choices_With_Zero_Fake_Defaults()
    {
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(2)));
        var view = await screen.Open();
        Assert.NotNull(view);
        var json = view.View.GetRawText();

        Assert.Contains("Welcome to IntoChat", json, StringComparison.Ordinal);
        Assert.Contains("Start Private Local AI", json, StringComparison.Ordinal);
        Assert.Contains("Connect Cloud / BYOK", json, StringComparison.Ordinal);
        Assert.Contains("\"intentKind\":\"OpenWindow\"", json, StringComparison.Ordinal);
        Assert.Contains("\"arg\":\"vault-prompt\"", json, StringComparison.Ordinal);
        Assert.Contains("select:onboarding-model", json, StringComparison.Ordinal);
        Assert.Contains("Setup Needed", json, StringComparison.Ordinal);
        Assert.Contains("VOICE-TO-VOICE", json, StringComparison.Ordinal);
        Assert.Contains("SPEECH-TO-TEXT", json, StringComparison.Ordinal);
        Assert.Contains("TEXT-TO-SPEECH", json, StringComparison.Ordinal);
        Assert.Contains("EMBEDDINGS", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Instant Bridge", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task OnboardingScreen_Steps_3_4_And_5_Render_File_Access_Reject_Agreements_And_PreInstalled_Suite()
    {
        var provisioner = new FakeModelProvisioner();
        var registry = new FakeModelRegistry();

        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services => RegisterFakeAiProxies(services, provisioner, registry),
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");

        // Step 3: PC File Access & Cloud Privacy Notice
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(3)));
        var step3 = await screen.Open();
        Assert.NotNull(step3);
        var json3 = step3.View.GetRawText();
        Assert.Contains("Full Local PC Access (All Drives", json3, StringComparison.Ordinal);
        Assert.Contains("Selected Folders Only", json3, StringComparison.Ordinal);
        Assert.Contains("Cloud Model Privacy Notice", json3, StringComparison.Ordinal);

        // Toggle to Selected Folders Only
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingSetFileAccessScope("selected-folders")));
        var step3Restricted = await screen.Open();
        Assert.NotNull(step3Restricted);
        Assert.Contains("Manage Folders in IntoChat Files", step3Restricted.View.GetRawText(), StringComparison.Ordinal);

        // Step 4: Sovereignty & Custody
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(4)));
        var step4 = await screen.Open();
        Assert.NotNull(step4);
        var json4 = step4.View.GetRawText();
        Assert.Contains("No Terms. No Tracking. Just Yours.", json4, StringComparison.Ordinal);
        Assert.Contains("I Reject All Agreements", json4, StringComparison.Ordinal);

        // Step 5: Suite & Launch
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingRejectAgreements()));
        var step5 = await screen.Open();
        Assert.NotNull(step5);
        var json5 = step5.View.GetRawText();
        Assert.Contains("Ino is ready", json5, StringComparison.Ordinal);
        Assert.Contains("\"dockedExternally\":true", json5, StringComparison.Ordinal);
        Assert.Contains("Ino is floating on your desktop", json5, StringComparison.Ordinal);

        // Toggle floating companion OFF -> MascotStage docks back in-window
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingToggleFloatingCompanion()));
        var step5Docked = await screen.Open();
        Assert.NotNull(step5Docked);
        Assert.Contains("\"dockedExternally\":false", step5Docked.View.GetRawText(), StringComparison.Ordinal);

        // Toggle floating companion ON -> MascotStage steps back out
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingToggleFloatingCompanion()));
        var step5Reopened = await screen.Open();
        Assert.NotNull(step5Reopened);
        Assert.Contains("\"dockedExternally\":true", step5Reopened.View.GetRawText(), StringComparison.Ordinal);

        // Step 5 -> Step 4 recalls companion (OnboardingScreen calls ICompanion.Configure atomically)
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(4)));
        var backToStep4 = await screen.Open();
        Assert.NotNull(backToStep4);
        Assert.Contains("No Terms. No Tracking. Just Yours.", backToStep4.View.GetRawText(), StringComparison.Ordinal);
        Assert.Contains("\"dockedExternally\":false", backToStep4.View.GetRawText(), StringComparison.Ordinal);
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(5)));
        Assert.Contains("ArtCraft Studios", json5, StringComparison.Ordinal);
        Assert.Contains("IntoChat Files", json5, StringComparison.Ordinal);
        Assert.Contains("Start Chatting with Ino", json5, StringComparison.Ordinal);

        await screen.Dispatch(ScreenCommands.Sends(new OnboardingFinish()));
        var done = await screen.Open();
        Assert.NotNull(done);
        Assert.Contains("Ino is ready.", done.View.GetRawText(), StringComparison.Ordinal);
        Assert.True(await IsOnboardingCompletedAsync(host));
    }

    [Fact]
    public async Task OnboardingScreen_StartLocalOnboarding_Succeeds_And_Persists_Completion()
    {
        var provisioner = new FakeModelProvisioner();
        var registry = new FakeModelRegistry();

        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services => RegisterFakeAiProxies(services, provisioner, registry),
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(2)));
        await screen.Dispatch(ScreenCommands.Sends(new SelectOnboardingModel("qwen3:8b")));
        await screen.Dispatch(ScreenCommands.Sends(new StartLocalOnboarding("qwen3:8b")));

        var view = await screen.Open();
        Assert.NotNull(view);
        var json = view.View.GetRawText();

        Assert.Contains("\"label\":\"Ready\"", json, StringComparison.Ordinal);
        Assert.Contains("Private local AI ready (qwen3:8b).", json, StringComparison.Ordinal);
        Assert.Contains("Continue to Chat", json, StringComparison.Ordinal);
        Assert.Contains("\"intentKind\":\"CloseWindow\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("progress:onboarding-setup", json, StringComparison.Ordinal);
        Assert.Equal("qwen3:8b", provisioner.LastInstalledModelId);
        Assert.True(await IsOnboardingCompletedAsync(host));
    }

    [Fact]
    public async Task OnboardingScreen_StartLocalOnboarding_Failure_Shows_Fault_Banner_And_Retries_Cleanly()
    {
        var provisioner = new FakeModelProvisioner
        {
            InstallException = new InvalidOperationException("Network timeout while downloading weights."),
        };
        var registry = new FakeModelRegistry();

        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services => RegisterFakeAiProxies(services, provisioner, registry),
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(2)));
        await screen.Dispatch(ScreenCommands.Sends(new StartLocalOnboarding("qwen3:8b")));

        var failedView = await screen.Open();
        Assert.NotNull(failedView);
        var failedJson = failedView.View.GetRawText();

        Assert.Contains("banner:onboarding-error", failedJson, StringComparison.Ordinal);
        Assert.Contains("Network timeout while downloading weights.", failedJson, StringComparison.Ordinal);
        Assert.Contains("btn:onboarding-retry", failedJson, StringComparison.Ordinal);
        Assert.Contains("Retry", failedJson, StringComparison.Ordinal);
        Assert.DoesNotContain("Continue to Chat", failedJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"label\":\"Ready\"", failedJson, StringComparison.Ordinal);
        Assert.DoesNotContain("progress:onboarding-setup", failedJson, StringComparison.Ordinal);
        Assert.False(await IsOnboardingCompletedAsync(host));

        // Recover on retry
        provisioner.InstallException = null;
        await screen.Dispatch(ScreenCommands.Sends(new RetryOnboardingSetup()));

        var recoveredView = await screen.Open();
        Assert.NotNull(recoveredView);
        var recoveredJson = recoveredView.View.GetRawText();

        Assert.DoesNotContain("banner:onboarding-error", recoveredJson, StringComparison.Ordinal);
        Assert.Contains("\"label\":\"Ready\"", recoveredJson, StringComparison.Ordinal);
        Assert.Contains("Continue to Chat", recoveredJson, StringComparison.Ordinal);
        Assert.True(await IsOnboardingCompletedAsync(host));
    }

    [Fact]
    public async Task OnboardingScreen_UseDetectedLocalModel_Success_And_Failure_Paths()
    {
        var provisioner = new FakeModelProvisioner();
        var registry = new FakeModelRegistry
        {
            BindException = new InvalidOperationException("Ollama daemon unavailable."),
        };

        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services => RegisterFakeAiProxies(services, provisioner, registry),
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(2)));
        await screen.Dispatch(ScreenCommands.Sends(new UseDetectedLocalModel("ollama/qwen3:8b")));

        var failedView = await screen.Open();
        Assert.NotNull(failedView);
        var failedJson = failedView.View.GetRawText();
        Assert.Contains("banner:onboarding-error", failedJson, StringComparison.Ordinal);
        Assert.Contains("Ollama daemon unavailable.", failedJson, StringComparison.Ordinal);
        Assert.DoesNotContain("Continue to Chat", failedJson, StringComparison.Ordinal);
        Assert.False(await IsOnboardingCompletedAsync(host));

        registry.BindException = null;
        await screen.Dispatch(ScreenCommands.Sends(new RetryOnboardingSetup()));

        var okView = await screen.Open();
        Assert.NotNull(okView);
        var okJson = okView.View.GetRawText();
        Assert.Contains("\"label\":\"Ready\"", okJson, StringComparison.Ordinal);
        Assert.Contains("Using existing local model (ollama/qwen3:8b).", okJson, StringComparison.Ordinal);
        Assert.Contains("Continue to Chat", okJson, StringComparison.Ordinal);
        Assert.Equal("ollama/qwen3:8b", registry.LastBoundModelId);
        Assert.True(await IsOnboardingCompletedAsync(host));
    }

    [Fact]
    public async Task OnboardingScreen_HardwareProbeFailure_Shows_Fallback_And_Retry_Button()
    {
        var provisioner = new FakeModelProvisioner
        {
            ProbeException = new InvalidOperationException("GPU probe failed"),
        };
        var registry = new FakeModelRegistry();

        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services => RegisterFakeAiProxies(services, provisioner, registry),
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(2)));

        var view = await screen.Open();
        Assert.NotNull(view);
        var json = view.View.GetRawText();

        Assert.Contains(OnboardingScreen.HardwareProbeFallbackSummary, json, StringComparison.Ordinal);
        Assert.DoesNotContain("Probing hardware…", json, StringComparison.Ordinal);
        Assert.Contains("btn:onboarding-retry-hardware", json, StringComparison.Ordinal);

        provisioner.ProbeException = null;
        await screen.Dispatch(ScreenCommands.Sends(new RetryHardwareProbe()));

        var retried = await screen.Open();
        Assert.NotNull(retried);
        var retriedJson = retried.View.GetRawText();
        Assert.Contains("16 GB RAM", retriedJson, StringComparison.Ordinal);
        Assert.DoesNotContain("btn:onboarding-retry-hardware", retriedJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnboardingScreen_CloudByok_Completes_Only_After_PinVault_Saves_Provider_Key()
    {
        var provisioner = new FakeModelProvisioner();
        var registry = new FakeModelRegistry();

        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services => RegisterFakeAiProxies(services, provisioner, registry),
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>(new NeuronId(new BrainId("owner"), "app.onboarding", "default"));
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(2)));
        await screen.Dispatch(ScreenCommands.Sends(new OpenCloudOnboarding()));

        var waitingView = await screen.Open();
        Assert.NotNull(waitingView);
        var waitingJson = waitingView.View.GetRawText();
        Assert.DoesNotContain("\"label\":\"Ready\"", waitingJson, StringComparison.Ordinal);
        Assert.DoesNotContain("Continue to Chat", waitingJson, StringComparison.Ordinal);
        Assert.False(await IsOnboardingCompletedAsync(host));

        const string secretPlaintext = "sk-live-super-secret-value-9999";
        var vaultScreen = host.Brain.Get<ISecureVaultWindowScreen>("default");
        await vaultScreen.Dispatch(ScreenCommands.Sends(new CommitVaultPromptSecretSignal("OPENAI_API_KEY", secretPlaintext)));
        var vaultView = await vaultScreen.Open();
        Assert.NotNull(vaultView);
        var vaultJson = vaultView.View.GetRawText();
        Assert.Contains("Saved OPENAI_API_KEY", vaultJson, StringComparison.Ordinal);
        Assert.DoesNotContain(secretPlaintext, vaultJson, StringComparison.Ordinal);

        var readyView = await screen.Open();
        Assert.NotNull(readyView);
        var readyJson = readyView.View.GetRawText();

        Assert.Contains("\"label\":\"Ready\"", readyJson, StringComparison.Ordinal);
        Assert.Contains("Connected openai via PIN-Vault.", readyJson, StringComparison.Ordinal);
        Assert.Contains("Continue to Chat", readyJson, StringComparison.Ordinal);
        Assert.DoesNotContain(secretPlaintext, readyJson, StringComparison.Ordinal);
        Assert.True(await IsOnboardingCompletedAsync(host));
    }

    private static async Task<bool> IsOnboardingCompletedAsync(SoftwareTestHarness<SettingsPackage> host)
    {
        var settings = await host.Brain
            .Get<IUserSettings>(new NeuronId(new BrainId("owner"), "os.settings", IUserSettings.DefaultKey))
            .Read();
        return settings.OnboardingCompleted;
    }

    private static void RegisterFakeAiProxies(
        IServiceCollection services,
        FakeModelProvisioner provisioner,
        FakeModelRegistry registry)
    {
        services.AddSingleton<IIncomingGrainCallFilter>(new TestOwnerCallerFilter("owner"));
        var existing = services.LastOrDefault(static d => d.ServiceType == typeof(INeuronProxies));
        services.RemoveAll<INeuronProxies>();
        services.AddSingleton<INeuronProxies>(sp =>
        {
            INeuronProxies? inner = existing?.ImplementationInstance as INeuronProxies
                ?? (existing?.ImplementationFactory?.Invoke(sp) as INeuronProxies)
                ?? (existing?.ImplementationType is { } t ? ActivatorUtilities.CreateInstance(sp, t) as INeuronProxies : null);
            return new FakeAiNeuronProxies(inner, provisioner, registry);
        });
    }

    private sealed class TestOwnerCallerFilter(string brainId) : IIncomingGrainCallFilter
    {
        public async Task Invoke(IIncomingGrainCallContext context)
        {
            using var _ = OrleansCallerAmbient.Instance.Enter(Caller.OfPerson(new BrainId(brainId), brainId));
            await context.Invoke();
        }
    }

    private sealed class FakeAiNeuronProxies(
        INeuronProxies? inner,
        IModelProvisioner provisioner,
        IModelRegistry registry) : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class
        {
            if (typeof(T) == typeof(IModelProvisioner))
            {
                return (T)(object)provisioner;
            }

            if (typeof(T) == typeof(IModelRegistry))
            {
                return (T)(object)registry;
            }

            return inner is not null
                ? inner.Get<T>(id)
                : throw new InvalidOperationException($"No proxy registered for {typeof(T).FullName}.");
        }
    }

    private abstract class FakeNeuronBase : INeuron
    {
        public Task Fire(Impulse<Signal> impulse) => Task.CompletedTask;
        public IAsyncEnumerable<Impulse<Signal>> Propagate(Impulse<Signal> impulse, CancellationToken ct = default) => AsyncEnumerable.Empty<Impulse<Signal>>();
        public Task Connect(SynapseEdge edge, CancellationToken ct = default) => Task.CompletedTask;
        public Task Disconnect(SynapseId id, CancellationToken ct = default) => Task.CompletedTask;
        public ValueTask<SynapseEdge[]> Synapses() => ValueTask.FromResult(Array.Empty<SynapseEdge>());
        public Task Reinforce(CauseId cause, Outcome outcome, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeModelProvisioner : FakeNeuronBase, IModelProvisioner
    {
        public Exception? ProbeException { get; set; }
        public Exception? InstallException { get; set; }
        public string? LastInstalledModelId { get; private set; }

        public Task<HardwareCapabilityProfile> ProbeHardwareAsync(CancellationToken ct = default)
        {
            if (ProbeException is not null)
            {
                throw ProbeException;
            }

            return Task.FromResult(new HardwareCapabilityProfile(
                RamBytes: 16L * 1024 * 1024 * 1024,
                VramBytes: 8L * 1024 * 1024 * 1024,
                FreeDiskBytes: 100L * 1024 * 1024 * 1024,
                Accelerators: [Accelerator.Metal],
                RecommendedTier: 2));
        }

        public Task<DownloadJob> EnsureInstalledAsync(ModelId modelId, bool promoteRoleWhenReady = false, CancellationToken ct = default)
        {
            if (InstallException is not null)
            {
                throw InstallException;
            }

            LastInstalledModelId = modelId.Value;
            return Task.FromResult(new DownloadJob(modelId, DownloadState.Ready, 1024, 1024, promoteRoleWhenReady));
        }

        public Task PauseAsync(ModelId modelId, CancellationToken ct = default) => Task.CompletedTask;
        public Task ResumeAsync(ModelId modelId, CancellationToken ct = default) => Task.CompletedTask;
        public Task UninstallAsync(ModelId modelId, CancellationToken ct = default) => Task.CompletedTask;
        public Task<DownloadJob> ImportOfflinePackAsync(string packFilePath, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string> ExportOfflinePackAsync(ModelId modelId, string destinationPackPath, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<TransferSnapshot[]> ListTransfersAsync(CancellationToken ct = default) => Task.FromResult(Array.Empty<TransferSnapshot>());
        public Task<int> ReconcileTransfersAsync(CancellationToken ct = default) => Task.FromResult(0);
        public Task SubscribeProgressAsync(ITransferProgressObserver observer) => Task.CompletedTask;
        public Task UnsubscribeProgressAsync(ITransferProgressObserver observer) => Task.CompletedTask;
        public Task NotifyProgressAsync(TransferProgressTick tick) => Task.CompletedTask;
    }

    private sealed class FakeModelRegistry : FakeNeuronBase, IModelRegistry
    {
        public Exception? BindException { get; set; }
        public string? LastBoundModelId { get; private set; }

        public Task<ModelRegistrySnapshot> ReadAsync(CancellationToken ct = default)
            => Task.FromResult(new ModelRegistrySnapshot([], RoutingProfile.Balanced, [], DateTimeOffset.UnixEpoch));

        public Task<ModelManifest[]> ListManifestsAsync(CancellationToken ct = default)
            => Task.FromResult(Array.Empty<ModelManifest>());

        public Task RegisterManifestAsync(ModelManifest manifest, CancellationToken ct = default) => Task.CompletedTask;

        public Task<ResolvedRoute> ResolveAsync(ModelRole role, ModelAbilities required, int minContextTokens = 16384, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<ProviderRouterSnapshotDto> BindRoleAsync(ModelRole role, ModelId? modelId, CancellationToken ct = default)
        {
            if (BindException is not null)
            {
                throw BindException;
            }

            LastBoundModelId = modelId?.Value;
            return Task.FromResult(new ProviderRouterSnapshotDto(modelId?.Value ?? string.Empty, []));
        }

        public Task<ProviderRouterSnapshotDto> SetProfileAsync(RoutingProfile profile, CancellationToken ct = default)
            => Task.FromResult(new ProviderRouterSnapshotDto(string.Empty, []));

        public Task<ProviderRouterSnapshotDto> ReadRouterAsync(CancellationToken ct = default)
            => Task.FromResult(new ProviderRouterSnapshotDto(string.Empty, []));

        public Task<ProviderRouterSnapshotDto> SelectRouterModelAsync(string modelId, CancellationToken ct = default)
            => Task.FromResult(new ProviderRouterSnapshotDto(modelId, []));

        public Task<ProviderProbeResultDto> ProbeAsync(string? providerId = null, CancellationToken ct = default)
            => Task.FromResult(new ProviderProbeResultDto(true, "ok"));

        public Task SetProviderConfiguredAsync(string providerId, bool configured, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<ProviderRouterSnapshotDto> SetIntoChatEndpointAsync(string? endpointUrl, CancellationToken ct = default)
            => Task.FromResult(new ProviderRouterSnapshotDto(string.Empty, []) { IntoChatEndpoint = endpointUrl });

        public Task<ProviderRouterSnapshotDto> SetOpenAiEndpointAsync(string? endpointUrl, CancellationToken ct = default)
            => Task.FromResult(new ProviderRouterSnapshotDto(string.Empty, []));
    }
}
