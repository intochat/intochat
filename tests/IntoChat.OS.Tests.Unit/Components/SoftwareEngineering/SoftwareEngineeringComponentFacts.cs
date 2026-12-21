using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using IntoChat.OS.Apps;
using IntoChat.OS.Modules.AI.Prompts;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Linear;
using IntoChat.OS.Modules.RelateDb;
using IntoChat.OS.Modules.UI;
using IntoChat.OS.Modules.Workspace.DevBox;
using IntoChat.OS.Tests.Support.Fakes.Linear;
using IntoChat.SoftwareEngineering;
using IntoChat.SoftwareEngineering.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Tests.Unit.Components.SoftwareEngineering;

public sealed class SoftwareEngineeringComponentFacts
{
    private static void ConfigureScreenBaseline(TestOS os)
    {
        os.RegisterCatalog();
        os.Register(typeof(UiModule).Assembly);
        os.Register(typeof(SoftwareEngineeringModule).Assembly);
    }

    public static IEnumerable<TheoryDataRow<ScreenOperationCase>> EngineerOperations
        => ScreenBaseline.Cases(typeof(EngineerScreen), ConfigureScreenBaseline);

    [Theory, MemberData(nameof(EngineerOperations))]
    public Task EngineerScreenBaseline(ScreenOperationCase operation) => ScreenBaseline.RunAsync(operation);

    [Fact]
    public void SoftwareEngineeringModule_registers_shipped_experience_without_duplicate_compiled_apps()
    {
        var services = new ServiceCollection();
        SoftwareEngineeringModule.ConfigureServices(services, new ConfigurationBuilder().Build());
        using var sp = services.BuildServiceProvider();

        var appRegistrations = sp.GetServices<CompiledAppsRegistration>().ToArray();
        Assert.Empty(appRegistrations);

        var skillRegistrations = sp.GetServices<ShippedSkillRegistration>().ToArray();
        Assert.Contains(skillRegistrations, r => r.Bundle.Manifest.SkillId == SoftwareEngineeringSkill.Id);
    }

    [Fact]
    public async Task FeatureCatalog_excludes_swe_screens_from_BootSet_and_Listings_while_keeping_Find_compiled()
    {
        var services = new ServiceCollection();
        services.AddSingleton(new CompiledAppsRegistration(typeof(SoftwareEngineeringModule).Assembly));
        SoftwareEngineeringModule.ConfigureServices(services, new ConfigurationBuilder().Build());
        using var sp = services.BuildServiceProvider();

        var catalog = FeatureCatalog.From(sp);
        var bootSet = await catalog.BootSet();
        var listings = await catalog.Listings();

        foreach (var screenKey in SoftwareEngineeringSkill.ScreenAppKeys)
        {
            Assert.DoesNotContain(bootSet, item => string.Equals(item.Name, screenKey, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(listings, item => string.Equals(item.Name, screenKey, StringComparison.OrdinalIgnoreCase));

            var found = await catalog.Find(ShippedApps.Publisher, screenKey);
            Assert.NotNull(found);
            Assert.Equal(screenKey, found!.Name);
            Assert.False(string.IsNullOrWhiteSpace(found.CompiledType));
        }
    }

    [Fact]
    public void SoftwareEngineeringSkill_bundle_compiles_all_5_scripts_collapses_into_engineer_screen_and_embeds_3_features()
    {
        _ = typeof(UiModule).Assembly;
        _ = typeof(IRelateGraph).Assembly;
        _ = typeof(ILinearTeam).Assembly;
        _ = typeof(IMemory).Assembly;
        _ = typeof(IExperienceStore).Assembly;
        _ = typeof(SoftwareEngineeringModule).Assembly;

        var bundle = SoftwareEngineeringSkill.Bundle;
        Assert.Equal("intochat/software-engineering", bundle.Manifest.SkillId);
        Assert.Equal(64, bundle.Sha256.Length);
        Assert.True(SkillBundleSigning.VerifyBundleSignature(bundle, out var sigErr), sigErr);
        var safety = BundlePrivacyAndSafetyScanner.Scan(bundle, requireSigned: true, requireFeatureFiles: true);
        Assert.True(safety.Passed, string.Join(" | ", safety.Findings));

        string[] expectedScreens = ["engineer"];
        Assert.Equal(expectedScreens, bundle.Manifest.ScreenAppKeys!);

        var appBundle = EngineerScreen.Bundle;
        Assert.Null(appBundle.Manifest.Dock);
        Assert.False(appBundle.Manifest.Studio);
        Assert.Equal(AppLaunch.Maximized, appBundle.Manifest.Launch);

        Assert.Equal(3, bundle.FeatureFiles.Length);
        string[] expectedFeatures = ["swe-intake.feature", "swe-delivery.feature", "swe-qa-release.feature"];
        Assert.Equal(expectedFeatures, bundle.FeatureFiles.Select(static f => f.Path));
        foreach (var feature in bundle.FeatureFiles)
        {
            Assert.NotNull(SoftwareEngineeringSkill.TryReadEmbeddedResource(feature.Path));
            Assert.Contains("Feature:", feature.Content, StringComparison.Ordinal);
            Assert.Contains("Scenario:", feature.Content, StringComparison.Ordinal);
        }

        Assert.Equal(5, bundle.Scripts.Length);
        string[] expectedScriptIds = ["swe/intake", "swe/architect", "swe/scrum-master", "swe/developer", "swe/qa-release"];
        Assert.Equal(expectedScriptIds, bundle.Scripts.Select(static s => s.ScriptId));

        foreach (var script in bundle.Scripts)
        {
            Assert.False(string.IsNullOrWhiteSpace(script.Source));
            Assert.DoesNotContain("FallbackBehavior", script.Source, StringComparison.Ordinal);

            var compiled = AppPackageCompiler.Shared.CompileBehaviorScript(script.ScriptId, script.Source);
            Assert.True(
                compiled.Succeeded && compiled.Errors.Length == 0,
                $"Expected '{script.ScriptId}' to compile with 0 errors, got: {string.Join("; ", compiled.Errors)}");
            Assert.NotEmpty(compiled.AssemblyBytes);
            Assert.NotEmpty(compiled.Capabilities.SubscribedSignals);
        }
    }

    [Fact]
    public async Task ShippedShellAppsSeeder_AutoMountsCoreSkillsIdempotently_And_DelegateMission_TriggersSweIntake()
    {
        var ownerBrain = new BrainId("owner-closed-loop");
        var connectedPool = new ToggleableCompartmentSlotPool(connected: true);

        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<ISecretRedactor>(NoOpSecretRedactor.Instance)
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton<DigitalBrain.Scripting.ISimulatedScriptRunner>(new DigitalBrain.Runtime.Synapses.SimulationScriptRunner())
            .AddSingleton(TimeProvider.System)
            .AddSingleton<IProcessRunner>(new SystemProcessRunner())
            .AddSingleton<ICompartmentSlotPool>(connectedPool)
            .AddSingleton<DevBoxBackendRouter>()
            .AddSingleton<ILocalDevBoxExecutor>(new StubLocalDevBoxExecutor())
            .AddSingleton(new InMemoryLinearBackend());

        var emptyConfig = new ConfigurationBuilder().Build();
        ShippedShellAppsModule.RegisterServices(services);
        SoftwareEngineeringModule.ConfigureServices(services, emptyConfig);
        IntoChat.CreativeStudio.CreativeStudioModule.ConfigureServices(services, emptyConfig);
        var sp = services.BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = ownerBrain;
            o.Services = sp;
        });
        os.RegisterCatalog();
        os.Register(typeof(SoftwareEngineeringModule).Assembly);
        os.Register<BehaviorHostNeuron>();
        os.Register<ConversationNeuron>();
        os.Register<MemoryNeuron>();
        os.Register<WorkNeuron>();
        os.Register<DevBoxNeuron>();
        os.Register<InoWorkbenchNeuron>();
        os.Register<LinearTeamNeuron>();
        os.Register<LinearProjectNeuron>();
        os.Register<LinearIssueNeuron>();
        os.Register<ConnectedLinearCatalogNeuron>();
        os.Register<FakeLinearInbound>();
        os.Register<ScriptedSweIntakeLlmNeuron>();
        os.Register<StubRelateGraphNeuron>();

        var ct = TestContext.Current.CancellationToken;
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", ownerBrain));

        var seeder = sp.GetRequiredService<IDefaultBehaviorSeeder>();
        var host = os.Brain.Get<IBehaviorHost>();

        await seeder.EnsureMountedAsync(host, ct);
        var firstMounted = await host.ListMounted(ct);
        var firstMountedIds = firstMounted.Select(static m => m.ScriptId).ToHashSet(StringComparer.Ordinal);

        string[] expectedAutoMountedScripts =
        [
            InoBehaviorScripts.RouterScriptId,
            InoBehaviorScripts.InfraScriptId,
            "swe/intake",
            "swe/architect",
            "swe/scrum-master",
            "swe/developer",
            "swe/qa-release",
            "creative-studio/director",
            "creative-studio/brand-designer",
            "creative-studio/motion-director",
            "creative-studio/deck-producer",
            "guardian/idiom-advisor",
            "guardian/pr-diff-review",
            "architect/plan-gate",
        ];

        foreach (var expectedId in expectedAutoMountedScripts)
        {
            Assert.Contains(expectedId, firstMountedIds);
        }

        var sweManifest = Assert.Single(firstMounted, static m => m.ScriptId == "swe/intake");
        Assert.Equal("skill:intochat/software-engineering", sweManifest.ExperienceId);
        var studioManifest = Assert.Single(firstMounted, static m => m.ScriptId == "creative-studio/director");
        Assert.Equal("skill:intochat/creative-studio", studioManifest.ExperienceId);
        var guardianManifest = Assert.Single(firstMounted, static m => m.ScriptId == "guardian/idiom-advisor");
        Assert.Equal("skill:intochat/codebase-guardian", guardianManifest.ExperienceId);
        var dddArchitectManifest = Assert.Single(firstMounted, static m => m.ScriptId == "architect/plan-gate");
        Assert.Equal("skill:intochat/senior-csharp-ddd-architect", dddArchitectManifest.ExperienceId);

        var specialistHandles = await seeder.GetMountedSpecialistHandlesAsync(host, ct);
        Assert.Equal(["architect", "software-engineering", "creative-director", "creative-studio", "lottie-creator"], specialistHandles);

        // Second EnsureMountedAsync call is strictly idempotent.
        await seeder.EnsureMountedAsync(host, ct);
        var secondMounted = await host.ListMounted(ct);
        Assert.Equal(firstMounted.Length, secondMounted.Length);

        var inoDefinition = InoAssistantDefinition.For(settings: null);
        Assert.Contains("screen_compose", inoDefinition.Instructions, StringComparison.Ordinal);
        Assert.Contains("Tool discipline", InoAssistantDefinition.BuildToolDisciplineLayer(1), StringComparison.Ordinal);

        var workbench = os.Brain.Get<IInoWorkbench>(IInoWorkbench.DefaultKey);
        var delegated = await workbench.DelegateMission(
            "Build multi-story billing module",
            targetExperience: "software-engineering",
            conversationId: "conversations/main",
            ct: ct);

        Assert.True(delegated.Routed);
        Assert.Equal("software-engineering", delegated.TargetExperience);
        Assert.Equal("main", delegated.ConversationId);

        StoryRefinementRequested? publishedRefinement = null;
        var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var page = await os.Journal(ownerBrain).Read(0, 1000, ct);
            var allSignals = page.Signals.Select(static s => s.Signal).ToArray();
            var routedSignal = allSignals.OfType<ExperienceRequestRouted>().FirstOrDefault();
            publishedRefinement = allSignals.OfType<StoryRefinementRequested>().FirstOrDefault();
            if (routedSignal is not null && publishedRefinement is not null)
            {
                Assert.Equal("software-engineering", routedSignal.ExperienceId);
                Assert.Equal("Build multi-story billing module", routedSignal.Text);
                break;
            }

            await Task.Delay(50, ct);
        }

        var postMounted = await host.ListMounted(ct);
        var intakeSnap = postMounted.FirstOrDefault(static m => m.ScriptId == "swe/intake");
        Assert.True(publishedRefinement is not null, $"StoryRefinementRequested missing; swe/intake status={intakeSnap?.Status}, err={intakeSnap?.LastError}");
        Assert.Equal("billing-module", publishedRefinement!.ProjectSlug);
        Assert.Equal("billing-mvp", publishedRefinement.MilestoneSlug);

        var devBoxInfo = await os.Brain.Get<IDevBox>(SweExperienceDefaults.DefaultDevBoxKey).Status(ct);
        Assert.Equal(DevBoxPlacementKind.OrchestratedSlot, devBoxInfo.Placement.Kind);
    }

    [Fact]
    public async Task DevBoxBackendRouter_And_InoWorkbench_AutoPreferOrchestratedSlotWhenConnected_AndFallBackToLocalDirect()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempDir = Path.Combine(Path.GetTempPath(), "ic-slot-autopref-" + Guid.NewGuid().ToString("N"));
        var localRepo = Path.Combine(tempDir, "local-repo");
        Directory.CreateDirectory(localRepo);

        try
        {
            var runner = new SystemProcessRunner();
            await RunGitCheckedAsync(runner, localRepo, ct, "init", "-b", "main");
            await RunGitCheckedAsync(runner, localRepo, ct, "config", "user.name", "TestOwner");
            await RunGitCheckedAsync(runner, localRepo, ct, "config", "user.email", "owner@test.local");
            await File.WriteAllTextAsync(Path.Combine(localRepo, "README.md"), "# Test Repo\r\n", ct);
            await RunGitCheckedAsync(runner, localRepo, ct, "add", "-A");
            await RunGitCheckedAsync(runner, localRepo, ct, "commit", "-m", "init");

            var slotPool = new ToggleableCompartmentSlotPool(connected: true);
            var brainConnected = new BrainId("brain-slot-connected");
            var servicesConnected = new ServiceCollection()
                .AddLogging()
                .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
                .AddSingleton<IProcessRunner>(runner)
                .AddSingleton(TimeProvider.System)
                .AddSingleton<ICompartmentSlotPool>(slotPool)
                .AddSingleton<ILocalDevBoxExecutor>(new StubLocalDevBoxExecutor())
                .AddSingleton<DevBoxBackendRouter>()
                .BuildServiceProvider();

            var routerConnected = servicesConnected.GetRequiredService<DevBoxBackendRouter>();
            var placementConnected = await routerConnected.ResolveInitialPlacementAsync(brainConnected, spec: null, ct);
            Assert.Equal(DevBoxPlacementKind.OrchestratedSlot, placementConnected.Kind);

            await using (var osConnected = TestOS.Local(o =>
            {
                o.DefaultBrain = brainConnected;
                o.Services = servicesConnected;
            }))
            {
                osConnected.Register<InoWorkbenchNeuron>();
                using var person = osConnected.Edge.Enter(osConnected.Edge.Person("owner", "owner", brainConnected));
                var wbConnected = osConnected.Brain.Get<IInoWorkbench>(IInoWorkbench.DefaultKey);

                var slotWt = await wbConnected.PrepareWorktree("billing-slot-feature", repositoryPath: localRepo, ct: ct);
                Assert.StartsWith("slot://", slotWt.WorktreePath, StringComparison.Ordinal);
                Assert.StartsWith("slot-", slotWt.WorktreeId, StringComparison.Ordinal);

                var mainContent = await wbConnected.ReadFile("README.md", worktreeId: null, ct: ct);
                Assert.Equal("# Read from @main slot pool", mainContent);
            }

            // Explicit LocalDirect configuration overrides connected slot pool.
            var explicitLocalServices = new ServiceCollection()
                .AddSingleton<IConfiguration>(new ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["IntoChatOS:DevContainers:DefaultPlacement"] = "LocalDirect",
                    })
                    .Build())
                .AddSingleton<ICompartmentSlotPool>(slotPool)
                .AddSingleton<DevBoxBackendRouter>()
                .BuildServiceProvider();
            var explicitLocalPlacement = await explicitLocalServices.GetRequiredService<DevBoxBackendRouter>()
                .ResolveInitialPlacementAsync(brainConnected, spec: null, ct);
            Assert.Equal(DevBoxPlacementKind.LocalDirect, explicitLocalPlacement.Kind);

            // When orchestrator reports Connected = false, both DevBoxBackendRouter and InoWorkbench fall back to LocalDirect.
            slotPool.SetConnected(false);
            var placementDisconnected = await routerConnected.ResolveInitialPlacementAsync(brainConnected, spec: null, ct);
            Assert.Equal(DevBoxPlacementKind.LocalDirect, placementDisconnected.Kind);

            var brainLocal = new BrainId("brain-slot-offline");
            var servicesOffline = new ServiceCollection()
                .AddLogging()
                .AddSingleton<IConfiguration>(new ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["IntoChatOS:Home"] = Path.Combine(tempDir, "home"),
                    })
                    .Build())
                .AddSingleton<IProcessRunner>(runner)
                .AddSingleton(TimeProvider.System)
                .AddSingleton<ICompartmentSlotPool>(slotPool)
                .AddSingleton<ILocalDevBoxExecutor>(new StubLocalDevBoxExecutor())
                .BuildServiceProvider();

            await using (var osOffline = TestOS.Local(o =>
            {
                o.DefaultBrain = brainLocal;
                o.Services = servicesOffline;
            }))
            {
                osOffline.Register<InoWorkbenchNeuron>();
                using var person = osOffline.Edge.Enter(osOffline.Edge.Person("owner", "owner", brainLocal));
                var wbOffline = osOffline.Brain.Get<IInoWorkbench>(IInoWorkbench.DefaultKey);

                var localWt = await wbOffline.PrepareWorktree("billing-local-fallback", repositoryPath: localRepo, ct: ct);
                Assert.DoesNotContain("slot://", localWt.WorktreePath, StringComparison.Ordinal);
                Assert.True(Directory.Exists(localWt.WorktreePath));
                Assert.True(await wbOffline.CleanupWorktree(localWt.WorktreeId, ct));
            }
        }
        finally
        {
            try
            {
                Directory.Delete(tempDir, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _ = ex.Message;
            }
        }
    }

    private static async Task RunGitCheckedAsync(SystemProcessRunner runner, string workDir, CancellationToken ct, params string[] args)
    {
        var res = await runner.RunAsync("git", args, workDir, new Dictionary<string, string> { ["GIT_TERMINAL_PROMPT"] = "0" }, ct);
        Assert.True(res.ExitCode == 0, $"git {string.Join(' ', args)} failed ({res.ExitCode}): {res.Error} {res.Output}");
    }

    [Neuron("ai.llm"), StatelessNeuron]
    private sealed class ScriptedSweIntakeLlmNeuron : Neuron, ILLM
    {
        public Task<ModelDescriptor> Describe(ModelSelection? selection = null)
            => throw new NotSupportedException();

        public Task<InferenceResult> Generate(InferenceRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public async IAsyncEnumerable<InferenceUpdate> GenerateStreaming(
            InferenceRequest request,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public Task<string> Ask(string prompt, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default)
            => Task.FromResult("{}");

        public async IAsyncEnumerable<string> StreamAsync(
            string prompt,
            string? systemPrompt = null,
            ModelSelection? model = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public Task<string> ClassifyJson(
            string prompt,
            string jsonSchema,
            string? systemPrompt = null,
            ModelSelection? model = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult("""
                {
                  "kind": "planned",
                  "projectSlug": "billing-module",
                  "milestoneSlug": "billing-mvp",
                  "stories": [
                    { "title": "Billing contracts", "description": "Define billing contracts", "blockedBy": [] },
                    { "title": "Invoice processor", "description": "Implement invoice processor", "blockedBy": [0] }
                  ]
                }
                """);
    }

    [Neuron(IConnectionCatalog.TypeName)]
    private sealed class ConnectedLinearCatalogNeuron : Neuron, IConnectionCatalog
    {
        public Task Subscribed() => Task.CompletedTask;

        public Task<ConnectionCatalog> Read()
        {
            var row = new CatalogRow($"{Id.Brain.Value}/connection/linear/main", LinearModule.ManifestName, "main", ConnectionStatus.Connected, "Acme", DateTimeOffset.UtcNow);
            return Task.FromResult(new ConnectionCatalog { Rows = [row], Revision = 1 });
        }

        public Task<ConnectionsView> Project()
        {
            var row = new ConnectionRow(
                $"{Id.Brain.Value}/connection/linear/main",
                LinearModule.ManifestName,
                "main",
                LinearModule.ManifestName,
                "Acme",
                ConnectionStatus.Connected,
                null,
                0,
                ConnectionKind.Account,
                [],
                DateTimeOffset.UtcNow);
            return Task.FromResult(new ConnectionsView([row], []));
        }
    }

    [Neuron(IRelateGraph.TypeName), StatelessNeuron]
    private sealed class StubRelateGraphNeuron : Neuron, IRelateGraph
    {
        public Task<RelateQueryResult> QueryRead(string cypher, IReadOnlyDictionary<string, object?>? parameters = null, int maxRows = 1000, CancellationToken ct = default)
            => Task.FromResult(new RelateQueryResult([], [], 0.1));

        public Task<RelateQueryResult> Mutate(string cypher, IReadOnlyDictionary<string, object?>? parameters = null, CancellationToken ct = default)
            => Task.FromResult(new RelateQueryResult([], [], 0.1));

        public Task<RelateQueryResult> QueryBoundedAsync(string cypher, IReadOnlyDictionary<string, object?>? parameters, RelateQueryBounds bounds, CancellationToken ct = default)
            => Task.FromResult(new RelateQueryResult([], [], 0.1));

        public Task<RelateQueryResult> UpsertNodeAsync(string label, string keyProperty, object keyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
            => Task.FromResult(new RelateQueryResult([], [], 0.1));

        public Task<RelateQueryResult> UpsertRelationshipAsync(
            string fromLabel,
            string fromKeyProperty,
            object fromKeyValue,
            string relationshipType,
            string toLabel,
            string toKeyProperty,
            object toKeyValue,
            IReadOnlyDictionary<string, object?>? properties = null,
            CancellationToken ct = default)
            => Task.FromResult(new RelateQueryResult([], [], 0.1));

        public Task<RelateGraphSnapshot> SnapshotAsync(int maxNodes = 250, int maxRelationships = 500, CancellationToken ct = default)
            => Task.FromResult(new RelateGraphSnapshot([], [], new Dictionary<string, int>(), true));
    }

    private sealed class ToggleableCompartmentSlotPool(bool connected) : ICompartmentSlotPool
    {
        private volatile bool _connected = connected;
        private int _seq;

        public void SetConnected(bool value) => _connected = value;

        public Task<CompartmentPoolSnapshot> GetPoolSnapshotAsync(string? projectFilter = null, CancellationToken ct = default)
            => Task.FromResult(new CompartmentPoolSnapshot(
                Connected: _connected,
                Paused: false,
                PoolRamLimitBytes: 2L * 1024 * 1024 * 1024,
                LiveRamUsedBytes: 128L * 1024 * 1024,
                PoolCpuLimitCores: 4.0,
                ActiveSlots: _connected ? 1 : 0,
                ParkedSlots: 0,
                QueuedExecCount: 0,
                Slots: []));

        public Task<CompartmentSlotLease> AcquireAsync(
            string holder,
            string projectSlugOrPath,
            string? branchName = null,
            IReadOnlyList<string>? extraAllowedHosts = null,
            CancellationToken ct = default)
        {
            var id = $"slot-{Interlocked.Increment(ref _seq):D2}";
            return Task.FromResult(new CompartmentSlotLease(
                SlotId: id,
                ProjectKey: projectSlugOrPath,
                Holder: holder,
                State: CompartmentSlotState.Active,
                WorkspacePath: "/workspaces/project",
                AcquiredAt: DateTimeOffset.UtcNow));
        }

        public Task<CompartmentExecResult> ExecAsync(
            string holder,
            string slotId,
            IReadOnlyList<string> command,
            string? workingDirectory = null,
            CancellationToken ct = default)
            => Task.FromResult(new CompartmentExecResult(true, 0, string.Empty, string.Empty));

        public Task<string> ReadReadOnlyMainFileAsync(
            string projectSlugOrPath,
            string relativePath,
            int? startLine = null,
            int? endLine = null,
            CancellationToken ct = default)
            => Task.FromResult("# Read from @main slot pool");

        public Task<CompartmentSlotLease> ParkAsync(string holder, string slotId, CancellationToken ct = default)
            => AcquireAsync(holder, "project", ct: ct);

        public Task<CompartmentSlotLease> ResumeAsync(string holder, string slotId, CancellationToken ct = default)
            => AcquireAsync(holder, "project", ct: ct);

        public Task ReleaseAsync(string holder, string slotId, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    private sealed class StubLocalDevBoxExecutor : ILocalDevBoxExecutor
    {
        public Task<DevBoxAgentResponse> ExecuteAsync(DevBoxAgentRequest request, CancellationToken ct = default)
            => Task.FromResult(new DevBoxAgentResponse(Ok: true, WorkspaceRoot: request.WorkspaceRoot));
    }

    private sealed class NoOpSecretRedactor : ISecretRedactor
    {
        public static readonly NoOpSecretRedactor Instance = new();

        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken) => ValueTask.FromResult(text);

        public ValueTask<int> TailLength(CancellationToken cancellationToken) => ValueTask.FromResult(0);
    }
}
