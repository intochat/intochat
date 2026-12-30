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
        var root = ViewQuery.From(view);

        root.AssertContainsText("Welcome to IntoChat");
        root.SingleByKind("lottie")
            .AssertString("source", "assets/lottie/welcome_intochat.lottie")
            .AssertString("loopMarker", "cursor_blink")
            .AssertBool("adaptThemeColors", true);
        root.Find("mascot-stage:ino")
            .AssertString("lottieAsset", "assets/lottie/mascots/ino/ino.lottie");
        root.AssertHasKey("textbox:companion-name");
        root.AssertHasKey("textbox:owner-name");

        await screen.Dispatch(ScreenCommands.Sends(new OnboardingStepMascot(1)));
        var afterStep = ViewQuery.From(await screen.Open());
        afterStep.Find("mascot-stage:sizzy")
            .AssertString("lottieAsset", "assets/lottie/mascots/sizzy/sizzy.lottie");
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
        var root = ViewQuery.From(await screen.Open());

        root.AssertContainsText("Welcome to IntoChat");
        root.AssertContainsText("Start Private Local AI");
        var cloudButton = root.Find("btn:onboarding-open-cloud")
            .AssertString("label", "Connect Cloud / BYOK");
        ViewQuery.From(cloudButton.GetProperty("intent")!.Value)
            .AssertString("intentKind", "OpenWindow")
            .AssertString("arg", "vault-prompt");
        root.AssertHasKey("select:onboarding-model");
        root.AssertContainsText("Setup Needed");
        root.AssertContainsText("VOICE-TO-VOICE");
        root.AssertContainsText("SPEECH-TO-TEXT");
        root.AssertContainsText("TEXT-TO-SPEECH");
        root.AssertContainsText("EMBEDDINGS");
        root.AssertDoesNotContainText("Instant Bridge", StringComparison.OrdinalIgnoreCase);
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
        var step3 = ViewQuery.From(await screen.Open());
        step3.AssertContainsText("Full Local PC Access (All Drives");
        step3.AssertContainsText("Selected Folders Only");
        step3.AssertContainsText("Cloud Model Privacy Notice");

        // Toggle to Selected Folders Only
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingSetFileAccessScope("selected-folders")));
        var step3Restricted = ViewQuery.From(await screen.Open());
        step3Restricted.AssertContainsText("Manage Folders in IntoChat Files");

        // Step 4: Sovereignty & Custody
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(4)));
        var step4 = ViewQuery.From(await screen.Open());
        step4.AssertContainsText("No Terms. No Tracking. Just Yours.");
        step4.AssertContainsText("I Reject All Agreements");

        // Step 5: Suite & Launch
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingRejectAgreements()));
        var step5 = ViewQuery.From(await screen.Open());
        step5.AssertContainsText("Ino is ready");
        step5.Find("mascot-ready:ino").AssertBool("dockedExternally", true);
        step5.AssertContainsText("Ino is floating on your desktop");

        // Toggle floating companion OFF -> MascotStage docks back in-window
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingToggleFloatingCompanion()));
        var step5Docked = ViewQuery.From(await screen.Open());
        step5Docked.Find("mascot-ready:ino").AssertBool("dockedExternally", false);

        // Toggle floating companion ON -> MascotStage steps back out
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingToggleFloatingCompanion()));
        var step5Reopened = ViewQuery.From(await screen.Open());
        step5Reopened.Find("mascot-ready:ino").AssertBool("dockedExternally", true);

        // Step 5 -> Step 4 recalls companion (OnboardingScreen calls ICompanion.Configure atomically)
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(4)));
        var backToStep4 = ViewQuery.From(await screen.Open());
        backToStep4.AssertContainsText("No Terms. No Tracking. Just Yours.");
        backToStep4.Find("mascot-custody:ino").AssertBool("dockedExternally", false);
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(5)));
        step5.AssertContainsText("ArtCraft Studios");
        step5.AssertContainsText("IntoChat Files");
        step5.AssertContainsText("Start Chatting with Ino");

        await screen.Dispatch(ScreenCommands.Sends(new OnboardingFinish()));
        var done = ViewQuery.From(await screen.Open());
        done.AssertContainsText("Ino is ready.");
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

        var root = ViewQuery.From(await screen.Open());
        root.Find(
            static n => string.Equals(n.Kind, "statusPill", StringComparison.Ordinal)
                && string.Equals(n.GetString("label"), "Ready", StringComparison.Ordinal),
            "statusPill with label 'Ready'");
        root.AssertContainsText("Private local AI ready (qwen3:8b).");
        var continueButton = root.Find("btn:onboarding-continue-chat")
            .AssertString("label", "Continue to Chat");
        ViewQuery.From(continueButton.GetProperty("intent")!.Value)
            .AssertString("intentKind", "CloseWindow");
        root.AssertNoKey("progress:onboarding-setup");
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

        var failedRoot = ViewQuery.From(await screen.Open());

        failedRoot.Find("banner:onboarding-error")
            .AssertContainsText("Network timeout while downloading weights.");
        failedRoot.Find("btn:onboarding-retry")
            .AssertString("label", "Retry");
        failedRoot.AssertNoKey("btn:onboarding-continue-chat");
        failedRoot.AssertDoesNotContainText("Continue to Chat");
        Assert.DoesNotContain(
            failedRoot.FindByKind("statusPill"),
            static n => string.Equals(n.GetString("label"), "Ready", StringComparison.Ordinal));
        failedRoot.AssertNoKey("progress:onboarding-setup");
        Assert.False(await IsOnboardingCompletedAsync(host));

        // Recover on retry
        provisioner.InstallException = null;
        await screen.Dispatch(ScreenCommands.Sends(new RetryOnboardingSetup()));

        var recoveredRoot = ViewQuery.From(await screen.Open());

        recoveredRoot.AssertNoKey("banner:onboarding-error");
        recoveredRoot.Find(
            static n => string.Equals(n.Kind, "statusPill", StringComparison.Ordinal)
                && string.Equals(n.GetString("label"), "Ready", StringComparison.Ordinal),
            "statusPill with label 'Ready'");
        recoveredRoot.Find("btn:onboarding-continue-chat")
            .AssertString("label", "Continue to Chat");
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

        var failedRoot = ViewQuery.From(await screen.Open());
        failedRoot.Find("banner:onboarding-error")
            .AssertContainsText("Ollama daemon unavailable.");
        failedRoot.AssertNoKey("btn:onboarding-continue-chat");
        failedRoot.AssertDoesNotContainText("Continue to Chat");
        Assert.False(await IsOnboardingCompletedAsync(host));

        registry.BindException = null;
        await screen.Dispatch(ScreenCommands.Sends(new RetryOnboardingSetup()));

        var okRoot = ViewQuery.From(await screen.Open());
        okRoot.Find(
            static n => string.Equals(n.Kind, "statusPill", StringComparison.Ordinal)
                && string.Equals(n.GetString("label"), "Ready", StringComparison.Ordinal),
            "statusPill with label 'Ready'");
        okRoot.AssertContainsText("Using existing local model (ollama/qwen3:8b).");
        okRoot.Find("btn:onboarding-continue-chat")
            .AssertString("label", "Continue to Chat");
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

        var root = ViewQuery.From(await screen.Open());

        root.AssertContainsText(OnboardingScreen.HardwareProbeFallbackSummary);
        root.AssertDoesNotContainText("Probing hardware…");
        root.AssertHasKey("btn:onboarding-retry-hardware");

        provisioner.ProbeException = null;
        await screen.Dispatch(ScreenCommands.Sends(new RetryHardwareProbe()));

        var retriedRoot = ViewQuery.From(await screen.Open());
        retriedRoot.AssertContainsText("16 GB RAM");
        retriedRoot.AssertNoKey("btn:onboarding-retry-hardware");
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

        var waitingRoot = ViewQuery.From(await screen.Open());
        Assert.DoesNotContain(
            waitingRoot.FindByKind("statusPill"),
            static n => string.Equals(n.GetString("label"), "Ready", StringComparison.Ordinal));
        waitingRoot.AssertNoKey("btn:onboarding-continue-chat");
        waitingRoot.AssertDoesNotContainText("Continue to Chat");
        Assert.False(await IsOnboardingCompletedAsync(host));

        const string secretPlaintext = "sk-live-super-secret-value-9999";
        var vaultScreen = host.Brain.Get<ISecureVaultWindowScreen>("default");
        await vaultScreen.Dispatch(ScreenCommands.Sends(new CommitVaultPromptSecretSignal("OPENAI_API_KEY", secretPlaintext)));
        var vaultRoot = ViewQuery.From(await vaultScreen.Open());
        vaultRoot.AssertContainsText("Saved OPENAI_API_KEY");
        vaultRoot.AssertDoesNotContainStringValue(secretPlaintext);

        var readyRoot = ViewQuery.From(await screen.Open());
        readyRoot.Find(
            static n => string.Equals(n.Kind, "statusPill", StringComparison.Ordinal)
                && string.Equals(n.GetString("label"), "Ready", StringComparison.Ordinal),
            "statusPill with label 'Ready'");
        readyRoot.AssertContainsText("Connected openai via PIN-Vault.");
        readyRoot.Find("btn:onboarding-continue-chat")
            .AssertString("label", "Continue to Chat");
        readyRoot.AssertDoesNotContainStringValue(secretPlaintext);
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
    }
}
