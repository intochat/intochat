using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Decisions;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using Orleans.Runtime;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.Skills;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Entities;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Workspace.Entities;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Apps.Tests.Unit.Marketplace;

public sealed class SkillPackagerAndMasteryFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static readonly BrainId ColdBrainB = new("cold-brain-b");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void CapabilityArtifact_OfSkill_SetsKindSkillAndEnforces20MiBCap()
    {
        var guardian = CodebaseGuardianSkill.Bundle;
        var artifact = CapabilityArtifact.OfSkill(guardian, "cas-abc", guardian.Sha256);

        Assert.Equal(CapabilityKind.Skill, artifact.Kind);
        Assert.Equal(3, (int)artifact.Kind);
        Assert.Equal("intochat/codebase-guardian", artifact.Id.Key);
        Assert.Equal(guardian.Manifest.Version, artifact.Version);
        Assert.Contains("entity.docs.official", artifact.Requirements.RequiredContracts);
        Assert.Contains("entity.vcs", artifact.Requirements.RequiredContracts);

        var oversized = guardian with
        {
            Manifest = guardian.Manifest with { TotalSizeBytes = SkillBundle.MaxBundleBytes + 1L },
        };
        Assert.Throws<InvalidDataException>(() => CapabilityArtifact.OfSkill(oversized, "cas-abc", guardian.Sha256));
    }

    [Fact]
    public void SkillWeightSerializer_RoundTripsFp32AndFp16_AndRejectsTamperedBlobs()
    {
        var guardian = CodebaseGuardianSkill.Bundle;
        var decoded = SkillWeightSerializer.Deserialize(guardian.CompiledHeads[0], guardian.WeightBlobs[0]);
        Assert.Equal(guardian.CompiledHeads[0].HeadId, decoded.HeadId);
        Assert.Equal(guardian.CompiledHeads[0].Dimensions, decoded.Tag.Dimensions);

        var (fp16Ref, fp16Blob, _) = SkillWeightSerializer.Serialize(decoded, useFloat16: true);
        var fp16Decoded = SkillWeightSerializer.Deserialize(fp16Ref, fp16Blob);
        Assert.Equal(decoded.Actions, fp16Decoded.Actions);
        Assert.Equal(decoded.Weights.Length, fp16Decoded.Weights.Length);

        var tamperedBlob = fp16Blob with { CasSha256 = new string('0', 64) };
        Assert.Throws<InvalidDataException>(() => SkillWeightSerializer.Deserialize(fp16Ref, tamperedBlob));
    }

    [Theory]
    [InlineData("home path windows", "Read file at C:\\Users\\alice\\secrets\\notes.txt")]
    [InlineData("home path unix", "Read file at /home/alice/.ssh/id_ed25519")]
    [InlineData("home path mac", "Read file at /Users/alice/Documents/diary.md")]
    [InlineData("email leak", "Contact alice.builder@example.com for credentials")]
    [InlineData("openai key", "Use key sk-abcdefghijklmnopqrstuvwxyz123456")]
    [InlineData("github pat", "Token ghp_abcdefghijklmnopqrstuvwxyz123456")]
    [InlineData("transcript leak", "User: tell me my password\nReply: secret")]
    public void BundlePrivacyAndSafetyScanner_RejectsPrivacyLeaksAndSecrets(string _, string leakedText)
    {
        var baseBundle = MeetingZettelkastenSkill.Bundle;
        var poisonedZettel = baseBundle.Expertise!.Zettels[0] with { Summary = leakedText };
        var poisoned = baseBundle with
        {
            Expertise = baseBundle.Expertise with { Zettels = [poisonedZettel] },
        };

        var report = BundlePrivacyAndSafetyScanner.Scan(poisoned, requireSigned: false);
        Assert.False(report.Passed);
        Assert.NotEmpty(report.Findings);
    }

    [Fact]
    public async Task SkillPackagerNeuron_PacksSignedBundle_AndRefusesPrivacyLeakOrFailingBdd()
    {
        var services = new ServiceCollection()
            .AddSingleton(new BrainResonanceCoordinator())
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .AddSingleton<ICapabilityCas, MemoryCapabilityCas>()
            .BuildServiceProvider();

        await using (var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        }))
        {
            os.Register<BrainMindNeuron>();
            os.Register<ResonanceFieldNeuron>();
            os.Register<DecisionGateNeuron>();
            os.Register<SkillPackagerNeuron>();
            os.Register<StubSkillNeuron>();
            os.Register<StubBehaviorHostNeuron>();

            using var person = os.Edge.Enter(os.Edge.Person("alice", "acct-alice", OwnerBrain));

            // Seed calibrated DecisionGate head + Graph B expertise + clean ISkill with valid .feature
            var gate = os.Brain.Get<IDecisionGate>();
            const string domain = "custom-guard";
            var perception = new EntityPerceptionService();
            for (var i = 0; i < 18; i++)
            {
                var action = i % 2 == 0 ? "use-span" : "use-grain";
                var prompt = i % 2 == 0
                    ? $"Use Span<float> TensorPrimitives zero-alloc buffer #{i}"
                    : $"Use Orleans Neuron single-writer concrete array #{i}";
                var vec = (await perception.InspectCodeTaskAsync(string.Empty, prompt, Ct)).Vector;
                await gate.RecordOutcomeAsync(new DecisionOutcome(domain, prompt, action, 1.0, vec, EntityPerceptionService.CodeStackRepresentation), Ct);
            }

            _ = await gate.CompileHeadAsync(domain, Ct);

            var resonance = os.Brain.Get<IResonanceField>();
            _ = await resonance.Observe(
                new KnotObservation(
                    PrimaryKnotId: "zettel:custom-guard-rule",
                    Modality: KnotModality.StablePattern,
                    ContentCasSha256: null,
                    EnvironmentAnchor: "skill:custom-guard",
                    TiedKnotIds: ["knot:span", "knot:custom-guard"],
                    OutcomeScore: 1.15f,
                    Summary: "Prefer Span<float> and Orleans single-writer purity."),
                Ct);

            var skill = os.Brain.Get<ISkill>(IScriptCursor.Name("custom-guard"));
            const string cleanSource = """
                using System;
                using IntoChat.OS.Modules.AI.Decisions;
                using IntoChat.OS.Modules.AI.Entities;

                await foreach (var ev in Brain.On<DecisionStimulus>(ct: ct))
                {
                    _ = ev.Signal;
                    _ = await Brain.Get<IDocumentationEntity>().SearchOfficialDocsAsync("Orleans", 1, ct);
                }
                """;
            await skill.SyncInstalled(
                new SkillInstalledSeed(
                    Title: "Custom Guard",
                    Summary: "Clean C# guard",
                    CSharpSource: cleanSource,
                    FeatureText: """
                        Feature: Custom Guard
                          Scenario: Verify clean script
                            Then script is valid
                            And script subscribes to "DecisionStimulus"
                        """,
                    Sha256: BehaviorScriptCompilation.ComputeSha256(cleanSource),
                    ConsentedContracts: ["entity.docs.official"]),
                Ct);

            var packager = os.Brain.Get<ISkillPackager>();
            var packResult = await packager.PackAsync("acct-alice/custom-guard", "1.0.0", ct: Ct);

            Assert.True(packResult.Succeeded, packResult.Error);
            Assert.NotNull(packResult.Bundle);
            Assert.NotNull(packResult.CasHash);
            Assert.True(packResult.SafetyScan.Passed);
            Assert.True(packResult.SafetyScan.InspectedBytes <= SkillBundle.MaxBundleBytes);
            Assert.True(SkillBundleSigning.VerifyBundleSignature(packResult.Bundle!, out var sigErr), sigErr);
            Assert.Single(packResult.Bundle!.CompiledHeads);

            // Privacy leak in skill source MUST refuse packaging
            await skill.SyncInstalled(
                new SkillInstalledSeed(
                    Title: "Leaky Guard",
                    Summary: "Contains secret",
                    CSharpSource: "var token = \"ghp_secret1234567890abcdef\";\nawait Task.CompletedTask;",
                    FeatureText: "Feature: Leak\n  Scenario: Leak check\n    Then script is valid",
                    Sha256: "abc",
                    ConsentedContracts: []),
                Ct);
            var leakPack = await packager.PackAsync("acct-alice/custom-guard", "1.0.0", ct: Ct);
            Assert.False(leakPack.Succeeded);
            Assert.False(leakPack.SafetyScan.Passed);
        }

        // Failing .feature via IRoslynSandboxBridge MUST refuse packaging
        using var failingServices = new ServiceCollection()
            .AddSingleton(new BrainResonanceCoordinator())
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .AddSingleton<IRoslynSandboxBridge>(new StubBddBridge(pass: false))
            .BuildServiceProvider();
        await using var failingOs = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = failingServices;
        });
        failingOs.Register<BrainMindNeuron>();
        failingOs.Register<ResonanceFieldNeuron>();
        failingOs.Register<DecisionGateNeuron>();
        failingOs.Register<SkillPackagerNeuron>();
        failingOs.Register<StubSkillNeuron>();
        using var person2 = failingOs.Edge.Enter(failingOs.Edge.Person("alice", "acct-alice", OwnerBrain));

        var failingSkill = failingOs.Brain.Get<ISkill>(IScriptCursor.Name("custom-guard"));
        await failingSkill.SyncInstalled(
            new SkillInstalledSeed(
                Title: "Custom Guard",
                Summary: "Clean C# guard",
                CSharpSource: "await Task.CompletedTask;",
                FeatureText: "Feature: Fail\n  Scenario: Failing scenario\n    Then it fails",
                Sha256: "abc",
                ConsentedContracts: []),
            Ct);

        var failedPack = await failingOs.Brain.Get<ISkillPackager>().PackAsync("acct-alice/custom-guard", "1.0.0", ct: Ct).WaitAsync(TimeSpan.FromSeconds(15), Ct);
        Assert.False(failedPack.Succeeded);
        Assert.Null(failedPack.Bundle);
    }

    [Fact]
    public async Task SkillMasteryNeuron_PreservesPersonalWeights_AlignsForeignVectors_InhibitsInOneTurn_AndUninstallsCleanly()
    {
        var satStub = new StubCapabilitySatisfaction(satisfied: true);
        var cas = new MemoryCapabilityCas();
        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .AddSingleton<ICapabilityCas>(cas)
            .AddSingleton<ICapabilitySatisfaction>(satStub)
            .AddSingleton(new FeatureCatalog([typeof(AppsModule).Assembly]))
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = ColdBrainB;
            o.Services = services;
        });
        os.Register<BrainMindNeuron>();
        os.Register<ResonanceFieldNeuron>();
        os.Register<DecisionGateNeuron>();
        os.Register<InstallationLedgerNeuron>();
        os.Register<InstallationActivationProjection>();
        os.Register<SkillMasteryNeuron>();
        os.Register<StubBehaviorHostNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("bob", "acct-bob", ColdBrainB));

        // Seed a personal head in IDecisionGate on "swe.architecture-gate" BEFORE mastering skill
        var gate = os.Brain.Get<IDecisionGate>();
        var perception = new EntityPerceptionService();
        for (var i = 0; i < 6; i++)
        {
            var prompt = $"Personal workflow rule #{i}";
            var vec = (await perception.InspectCodeTaskAsync(string.Empty, prompt, Ct)).Vector;
            await gate.RecordOutcomeAsync(new DecisionOutcome("swe.architecture-gate", prompt, "personal-custom-action", 1.0, vec, EntityPerceptionService.CodeStackRepresentation), Ct);
        }

        var personalHeadBefore = await gate.CompileHeadAsync("swe.architecture-gate", Ct);
        Assert.Equal(["personal-custom-action"], personalHeadBefore.Actions);

        // Missing entity contract MUST refuse mastery
        var architectBundle = SeniorCSharpDddArchitectSkill.Bundle;
        satStub.SatisfiedFlag = false;
        var mastery = os.Brain.Get<ISkillMastery>();
        var refused = await mastery.MasterAsync(architectBundle, architectBundle.Sha256, Ct);
        Assert.False(refused.Succeeded);
        Assert.False(refused.EntitiesBound);
        Assert.NotEmpty(refused.MissingEntities);

        // Satisfied entity contracts -> MasterAsync succeeds and preserves personal head!
        satStub.SatisfiedFlag = true;
        var mastered = await mastery.MasterAsync(architectBundle, architectBundle.Sha256, Ct);
        Assert.True(mastered.Succeeded, mastered.Error);
        Assert.True(mastered.SignatureVerified);
        Assert.True(mastered.EntitiesBound);
        Assert.True(mastered.BddVerified);
        Assert.Equal("skill:intochat/senior-csharp-ddd-architect", mastered.OverlayAnchor);

        var headsAfter = await gate.ReadHeadsAsync(Ct);
        var preservedPersonal = Assert.Single(headsAfter, static h => h.Domain == "swe.architecture-gate");
        Assert.Equal(personalHeadBefore.WeightsSha256, preservedPersonal.WeightsSha256);
        Assert.Contains(headsAfter, static h => h.Domain == "skill:intochat/senior-csharp-ddd-architect:swe.architecture-gate");

        // Foreign non-384 VectorTag head aligns cleanly via ProcrustesCompassAligner onto 384-d space
        var foreignBundle = BuildForeignDimensionSkillBundle();
        var foreignMastered = await mastery.MasterAsync(foreignBundle, foreignBundle.Sha256, Ct);
        Assert.True(foreignMastered.Succeeded, foreignMastered.Error);
        var alignedHead = Assert.Single(await gate.ReadHeadsAsync(Ct), static h => h.Domain == "foreign.custom.domain");
        Assert.Equal(384, alignedHead.Dimensions);
        Assert.Equal("aligned-384", alignedHead.Representation);

        // 1-turn -1.0f KnotInhibition inhibits the skill cleanly
        var inhibited = await mastery.InhibitAsync(architectBundle.Manifest.SkillId, Ct);
        Assert.True(inhibited);

        // Clean uninstall via InstallationLedgerNeuron leaves 0 residual scripts/installations
        var ledger = os.Get<IInstallationStore>(new NeuronId(ColdBrainB, "apps.installations", "main"));
        Assert.NotNull(await ledger.Read(CapabilityRef.Parse(architectBundle.Manifest.SkillId), Ct));
        Assert.True(await ledger.Remove(CapabilityRef.Parse(architectBundle.Manifest.SkillId), Ct));
        Assert.Null(await ledger.Read(CapabilityRef.Parse(architectBundle.Manifest.SkillId), Ct));

        var host = os.Brain.Get<IBehaviorHost>(IBehaviorHost.DefaultKey);
        var mounted = await host.ListMounted(Ct);
        Assert.DoesNotContain(mounted, m => string.Equals(m.ExperienceId, "skill:intochat/senior-csharp-ddd-architect", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task MarketplaceGrain_SupportsListReadUpsertSkills_AndBlocksReservedPublisherSpoof()
    {
        var servicesWithSkills = new ServiceCollection()
            .AddSingleton(new FeatureCatalog([typeof(AppsModule).Assembly]));
        ShippedSkillCatalog.Register(servicesWithSkills);
        using var sp = servicesWithSkills.BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = sp;
        })
            .RegisterModule<AppsModule>()
            .RegisterModule<IntoChat.OS.Modules.Diagnostics.DiagnosticsModule>()
            .RegisterModule<IntoChat.OS.Modules.UI.UiModule>()
            .Register<TestSkillMarketplaceNeuron>();

        var marketplace = os.Get<IMarketplace>(new NeuronId(new BrainId("system"), "apps.marketplace", "main"));

        // Spoofing reserved "intochat" publisher by a person must fail
        using (os.Edge.Enter(os.Edge.Person("alice", "acct-alice", new BrainId("alice"))))
        {
            // Shipped skills are discoverable and readable before any explicit UpsertSkill
            var initialSkills = await marketplace.ListSkills();
            Assert.True(initialSkills.Length >= 5);
            Assert.NotNull(await marketplace.ReadSkill(CodebaseGuardianSkill.SkillId));

            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.UpsertSkill(CodebaseGuardianSkill.Bundle));

            var aliceSkill = BuildCustomAliceSkill("acct-alice/alice-clean-skill", "acct-alice");
            await marketplace.UpsertSkill(aliceSkill);

            var listed = await marketplace.ListSkills();
            Assert.Contains(listed, m => m.SkillId == "acct-alice/alice-clean-skill");

            var readBack = await marketplace.ReadSkill("acct-alice/alice-clean-skill");
            Assert.NotNull(readBack);
            Assert.Equal(aliceSkill.Sha256, readBack!.Sha256);
        }
    }

    private static SkillBundle BuildForeignDimensionSkillBundle()
    {
        var foreignTag = new VectorTag("foreign-128", 2, "custom-128", 128, ["context"]);
        var cases = new List<DecisionTrainingCase>(24);
        for (var i = 0; i < 24; i++)
        {
            var vec = new float[128];
            var action = i % 2 == 0 ? "route-fast" : "route-deep";
            vec[i % 2 == 0 ? 3 : 77] = 1.0f;
            vec[(i % 16) + 10] = 0.25f;
            SimdOutcomeSlab.NormalizeInPlace(vec);
            cases.Add(new DecisionTrainingCase(action, vec, 1.0, foreignTag));
        }

        var head = VennHeadCompiler.Compile("foreign:head:v1", "foreign.custom.domain", HeadKind.Rank16BilinearAwr, foreignTag, cases);
        return ShippedSkillBuilder.FinalizeSignedBundle(
            skillId: "acct-bob/foreign-128-skill",
            title: "Foreign 128 Skill",
            summary: "Tests ProcrustesCompassAligner re-projection onto 384-d canonical compass.",
            icon: "compass",
            category: "Skill",
            requiredEntityContracts: [],
            heads: [head],
            zettels: [new GiExportedZettel("zettel:foreign-1", "Aligned foreign skill pattern.", KnotModality.StablePattern, "skill:acct-bob/foreign-128-skill", ["knot:foreign"], 1.1f)],
            rules: [],
            scripts: [],
            featureFiles: [new ExperienceFeatureFile("foreign.feature", "Feature: Foreign\n  Scenario: Align\n    Then script is valid")],
            heldOutPassAt1: 0.90,
            baselinePassAt1: 0.45,
            offloadRatio: 0.85);
    }

    private static SkillBundle BuildCustomAliceSkill(string skillId, string publisher)
    {
        var (priv, pub) = SkillBundleSigning.DeriveDeterministicKeyPair(publisher);
        var now = DateTimeOffset.UtcNow;
        var manifest = new SkillManifest(
            SkillId: skillId,
            Publisher: publisher,
            Version: "1.0.0",
            Title: "Alice Clean Skill",
            Summary: "Verified user skill.",
            Icon: "sparkles",
            Category: "Skill",
            RequiredEntityContracts: [],
            CompiledHeadCount: 0,
            ZettelCount: 1,
            RuleCount: 0,
            ScriptCount: 0,
            FeatureCount: 1,
            TotalSizeBytes: 0L,
            Sha256: string.Empty,
            PublishedAt: now);

        var unsigned = new SkillBundle(
            Manifest: manifest,
            CompiledHeads: [],
            WeightBlobs: [],
            Expertise: new GiExportedExpertisePack(skillId, now.ToUnixTimeMilliseconds(), [new GiExportedZettel("zettel:alice-1", "Clean coding rule.", KnotModality.StablePattern, $"skill:{skillId}", ["knot:clean"], 1.1f)], []),
            Scripts: [],
            FeatureFiles: [new ExperienceFeatureFile("alice.feature", "Feature: Alice\n  Scenario: Pass\n    Given clean input\n    Then pass")],
            EvalCertificate: new EvalCertificate(string.Empty, 1, 0.9, 0.4, 0.8, 0.02, 0, 1, 1, now, string.Empty, string.Empty),
            PublisherSignatureBase64: string.Empty,
            Sha256: string.Empty);

        return SkillBundleSigning.SignBundle(unsigned, priv, pub);
    }

    private sealed class StubCapabilitySatisfaction(bool satisfied) : ICapabilitySatisfaction
    {
        public bool SatisfiedFlag { get; set; } = satisfied;

        public Task<bool> Satisfied(string brain, string capability, CancellationToken ct)
            => Task.FromResult(SatisfiedFlag);
    }

    private sealed class StubBddBridge(bool pass) : IRoslynSandboxBridge
    {
        public Task<TResponse> CallRoslynAsync<TRequest, TResponse>(
            string operation,
            TRequest request,
            JsonTypeInfo<TRequest> requestTypeInfo,
            JsonTypeInfo<TResponse> responseTypeInfo,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<CompileScriptWireResponse> CompileBehaviorAsync(CompileScriptWireRequest request, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<VerifySkillWireResponse> VerifySkillAsync(VerifySkillWireRequest request, CancellationToken ct = default)
            => Task.FromResult(new VerifySkillWireResponse(
                ScriptId: request.ScriptId,
                FeatureName: "StubFeature",
                Passed: pass,
                TotalCount: 1,
                PassedCount: pass ? 1 : 0,
                FailedCount: pass ? 0 : 1,
                ElapsedMs: 1.0,
                Summary: pass ? "Passed" : "Simulated BDD failure",
                Scenarios: []));
    }

    [Neuron("workspace.skill")]
    private sealed class StubSkillNeuron : Neuron, ISkill
    {
        private SkillSnapshot _snap = new("custom-guard", string.Empty, string.Empty, 0, string.Empty, string.Empty, string.Empty, false, [], [], [], null, null, DateTimeOffset.UtcNow);

        public Task<SkillSnapshot> Read(CancellationToken ct = default) => Task.FromResult(_snap);

        public Task<SkillEvolutionOutcome> Evolve(SkillEvolutionRequest request, CancellationToken ct = default)
            => Task.FromResult(new SkillEvolutionOutcome(true, true, true, false, 1, _snap.Sha256, [], [], [], [], null));

        public Task<SkillEvolutionOutcome> ApprovePending(CancellationToken ct = default)
            => Task.FromResult(new SkillEvolutionOutcome(true, true, true, false, 1, _snap.Sha256, [], [], [], [], null));

        public Task<bool> Unmount(CancellationToken ct = default)
            => Task.FromResult(true);

        public Task<SkillSnapshot> SyncInstalled(SkillInstalledSeed seed, CancellationToken ct = default)
        {
            _snap = new SkillSnapshot(
                _snap.SkillId,
                seed.Title,
                seed.Summary,
                1,
                seed.CSharpSource,
                seed.FeatureText,
                seed.Sha256,
                true,
                [],
                seed.ConsentedContracts,
                seed.ConsentedContracts,
                null,
                null,
                DateTimeOffset.UtcNow);
            return Task.FromResult(_snap);
        }
    }

    [Neuron("behavior.host")]
    private sealed class StubBehaviorHostNeuron : Neuron, IBehaviorHost
    {
        private readonly Dictionary<string, BehaviorScriptManifest> _mounted = new(StringComparer.OrdinalIgnoreCase);

        public Task<BehaviorCapabilities> InspectCapabilities(string scriptId, string csharpSource, CancellationToken ct = default)
            => Task.FromResult(new BehaviorCapabilities(scriptId, BehaviorScriptCompilation.ComputeSha256(csharpSource), [], [], [], true, []));

        public Task<BehaviorMountResult> Mount(string scriptId, string csharpSource, string approvedSha256, string? experienceId = null, CancellationToken ct = default)
        {
            var manifest = new BehaviorScriptManifest(
                scriptId,
                approvedSha256,
                [],
                [],
                BehaviorMountStatus.Running,
                [],
                experienceId,
                DateTimeOffset.UtcNow,
                null,
                0,
                csharpSource);
            _mounted[scriptId] = manifest;
            return Task.FromResult(new BehaviorMountResult(true, manifest, []));
        }

        public Task<bool> Unmount(string scriptId, CancellationToken ct = default)
            => Task.FromResult(_mounted.Remove(scriptId));

        public Task<BehaviorScriptManifest[]> ListMounted(CancellationToken ct = default)
            => Task.FromResult<BehaviorScriptManifest[]>([.. _mounted.Values]);
    }

    [Neuron("apps.marketplace")]
    private sealed class TestSkillMarketplaceNeuron : Neuron, IMarketplace
    {
        private readonly MarketplaceGrain _grain;
        private readonly ContextCallerAmbient _callerAmbient = new();

        public TestSkillMarketplaceNeuron(IServiceProvider? services = null)
        {
            var catalog = services?.GetService<FeatureCatalog>();
            var shipped = services?.GetService<IEnumerable<ShippedExperienceRegistration>>();
            var shippedSkills = services?.GetService<IEnumerable<ShippedSkillRegistration>>();
            var time = services?.GetService<TimeProvider>();
            _grain = new MarketplaceGrain(new InMemoryMarketplaceState(), catalog, shipped, _callerAmbient, time, cas: null, shippedSkills: shippedSkills);
        }

        private MarketplaceGrain WithCaller()
        {
            _callerAmbient.Current = Context.Caller;
            return _grain;
        }

        public Task<MarketplaceListing[]> List() => WithCaller().List();
        public Task<MarketplaceListing?> Read(string publisher, string name) => WithCaller().Read(publisher, name);
        public Task Upsert(MarketplaceListing listing) => WithCaller().Upsert(listing);
        public Task Remove(string publisher, string name) => WithCaller().Remove(publisher, name);
        public Task<ExperienceManifest[]> ListExperiences() => WithCaller().ListExperiences();
        public Task<ExperienceBundle?> ReadExperience(string experienceId) => WithCaller().ReadExperience(experienceId);
        public Task UpsertExperience(ExperienceBundle bundle) => WithCaller().UpsertExperience(bundle);
        public Task RemoveExperience(string experienceId) => WithCaller().RemoveExperience(experienceId);
        public Task<SkillManifest[]> ListSkills() => WithCaller().ListSkills();
        public Task<SkillBundle?> ReadSkill(string skillId) => WithCaller().ReadSkill(skillId);
        public Task UpsertSkill(SkillBundle bundle) => WithCaller().UpsertSkill(bundle);
        public Task<PublicProfileMetadata?> ReadPublicProfile(string handle) => WithCaller().ReadPublicProfile(handle);
        public Task<PublicProfileMetadata[]> SearchPublicProfiles(string prefix, int take = 10) => WithCaller().SearchPublicProfiles(prefix, take);
        public Task UpsertPublicProfile(PublicProfileMetadata profile) => WithCaller().UpsertPublicProfile(profile);

        private sealed class ContextCallerAmbient : ICallerAmbient
        {
            public Caller? Current { get; set; }
        }

        private sealed class InMemoryMarketplaceState : IPersistentState<MarketplaceState>
        {
            public MarketplaceState State { get; set; } = new();
            public string Etag => "test";
            public bool RecordExists { get; private set; }
            public Task ClearStateAsync() { State = new(); RecordExists = false; return Task.CompletedTask; }
            public Task ReadStateAsync() => Task.CompletedTask;
            public Task WriteStateAsync() { RecordExists = true; return Task.CompletedTask; }
        }
    }
}
