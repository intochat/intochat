using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Decisions;
using DigitalBrain.Graph;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using Orleans.Runtime;
using DigitalBrain.Testing;
using IntoChat.CreativeStudio;
using IntoChat.OS.Apps.Marketplace;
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
using IntoChat.OS.UI;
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

        var tamperedMetaRef = fp16Ref with { Actions = ["forged-action-a", "forged-action-b"] };
        Assert.Throws<InvalidDataException>(() => SkillWeightSerializer.Deserialize(tamperedMetaRef, fp16Blob));
    }

    [Fact]
    public async Task TamperingHeadActionsOrRuleBindings_FailsDigestSignatureAndMastery()
    {
        var guardian = CodebaseGuardianSkill.Bundle;

        // 1. Tamper CompiledHeads[0].Actions
        var tamperedHeadRef = guardian.CompiledHeads[0] with
        {
            Actions = [.. guardian.CompiledHeads[0].Actions.Reverse()],
        };
        var tamperedHeadBundle = guardian with
        {
            CompiledHeads = [tamperedHeadRef, .. guardian.CompiledHeads.Skip(1)],
        };
        var tamperedHeadDigest = SkillBundle.ComputeDigest(
            tamperedHeadBundle.Manifest,
            tamperedHeadBundle.CompiledHeads,
            tamperedHeadBundle.WeightBlobs,
            tamperedHeadBundle.Expertise,
            tamperedHeadBundle.Scripts,
            tamperedHeadBundle.FeatureFiles);
        Assert.NotEqual(guardian.Sha256, tamperedHeadDigest);
        Assert.False(SkillBundleSigning.VerifyBundleSignature(tamperedHeadBundle, out _));
        Assert.False(BundlePrivacyAndSafetyScanner.Scan(tamperedHeadBundle, requireSigned: true).Passed);

        // 2. Tamper Expertise.Rules[0].ContextBindings
        var origRule = guardian.Expertise!.Rules[0];
        var tamperedBindings = (origRule.ContextBindings ?? [])
            .Append(new GiExportedRuleBinding("tamperedKey", "tamperedVal"))
            .ToArray();
        var tamperedRuleBundle = guardian with
        {
            Expertise = guardian.Expertise with
            {
                Rules = [origRule with { ContextBindings = tamperedBindings }, .. guardian.Expertise.Rules.Skip(1)],
            },
        };
        var tamperedRuleDigest = SkillBundle.ComputeDigest(
            tamperedRuleBundle.Manifest,
            tamperedRuleBundle.CompiledHeads,
            tamperedRuleBundle.WeightBlobs,
            tamperedRuleBundle.Expertise,
            tamperedRuleBundle.Scripts,
            tamperedRuleBundle.FeatureFiles);
        Assert.NotEqual(guardian.Sha256, tamperedRuleDigest);
        Assert.False(SkillBundleSigning.VerifyBundleSignature(tamperedRuleBundle, out _));

        // MasterAsync MUST reject both tampered bundles
        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .AddSingleton<ICapabilityCas, MemoryCapabilityCas>()
            .AddSingleton<ICapabilitySatisfaction>(new StubCapabilitySatisfaction(satisfied: true))
            .BuildServiceProvider();
        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = ColdBrainB;
            o.Services = services;
        });
        os.Register<SkillMasteryNeuron>();
        using var person = os.Edge.Enter(os.Edge.Person("bob", "acct-bob", ColdBrainB));
        var mastery = os.Brain.Get<ISkillMastery>();

        var headReport = await mastery.MasterAsync(tamperedHeadBundle, guardian.Sha256, Ct);
        Assert.False(headReport.Succeeded);
        Assert.False(headReport.SignatureVerified);

        var ruleReport = await mastery.MasterAsync(tamperedRuleBundle, guardian.Sha256, Ct);
        Assert.False(ruleReport.Succeeded);
        Assert.False(ruleReport.SignatureVerified);
    }

    [Fact]
    public async Task UnboundEntityDocsOfficial_RefusesMasteryEvenWithNonNullServices()
    {
        // Deliberately omit ICapabilitySatisfaction, ai.entity.docs, and ai.decisions
        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .AddSingleton<ICapabilityCas, MemoryCapabilityCas>()
            .BuildServiceProvider();
        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = ColdBrainB;
            o.Services = services;
        });
        os.Register<SkillMasteryNeuron>();
        using var person = os.Edge.Enter(os.Edge.Person("bob", "acct-bob", ColdBrainB));

        var guardian = CodebaseGuardianSkill.Bundle;
        var report = await os.Brain.Get<ISkillMastery>().MasterAsync(guardian, guardian.Sha256, Ct);
        Assert.False(report.Succeeded);
        Assert.False(report.EntitiesBound);
        Assert.Contains("entity.docs.official", report.MissingEntities);
    }

    [Fact]
    public async Task SkillPackagerNeuron_ReExportPreservesAllGuardianScriptsRulesHeads_AndExcludesUnrelatedBrainState()
    {
        var services = new ServiceCollection()
            .AddSingleton(new BrainResonanceCoordinator())
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .AddSingleton<ICapabilityCas, MemoryCapabilityCas>()
            .AddSingleton<ICapabilitySatisfaction>(new StubCapabilitySatisfaction(satisfied: true))
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<BrainMindNeuron>();
        os.Register<ResonanceFieldNeuron>();
        os.Register<TestOverlayDecisionGateNeuron>();
        os.Register<InstallationLedgerNeuron>();
        os.Register<InstallationActivationProjection>();
        os.Register<SkillMasteryNeuron>();
        os.Register<SkillPackagerNeuron>();
        os.Register<StubSkillNeuron>();
        os.Register<StubBehaviorHostNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("alice", "acct-alice", OwnerBrain));

        // Seed unrelated brain-wide head, Zettel, and mounted script BEFORE mastering Codebase Guardian
        var gate = os.Brain.Get<IDecisionGate>();
        await gate.MountSkillHeadAsync(
            "acct-alice/unrelated-brain-skill",
            new CompiledDecisionHeadDto("unrelated:v1", "unrelated.private.domain", nameof(HeadKind.CosineAbstention), "aligned-384", 1, "aligned-384", 4, ["x"], [1f, 0f, 0f, 0f], [0f], 1f, 0.5f, 0.01, true, "sha"),
            ct: Ct);

        var resonance = os.Brain.Get<IResonanceField>();
        _ = await resonance.Observe(
            new KnotObservation(
                PrimaryKnotId: "zettel:unrelated-brain-hobby",
                Modality: KnotModality.StablePattern,
                ContentCasSha256: null,
                EnvironmentAnchor: "skill:acct-alice/unrelated-hobby",
                TiedKnotIds: ["knot:hobby"],
                OutcomeScore: 1.15f,
                Summary: "Weekend woodworking and lathe tuning hobby notes."),
            Ct);

        // Master CodebaseGuardianSkill onto Brain A, sync feature to ISkill, and re-pack
        var guardian = CodebaseGuardianSkill.Bundle;
        var masterRes = await os.Brain.Get<ISkillMastery>().MasterAsync(guardian, guardian.Sha256, Ct);
        Assert.True(masterRes.Succeeded, masterRes.Error);

        var skill = os.Brain.Get<ISkill>(IScriptCursor.Name("codebase-guardian"));
        await skill.SyncInstalled(
            new SkillInstalledSeed(
                Title: guardian.Manifest.Title,
                Summary: guardian.Manifest.Summary,
                CSharpSource: guardian.Scripts[0].Source,
                FeatureText: guardian.FeatureFiles[0].Content,
                Sha256: guardian.Scripts[0].Sha256 ?? string.Empty,
                ConsentedContracts: guardian.Manifest.RequiredEntityContracts),
            Ct);

        var repacked = await os.Brain.Get<ISkillPackager>().PackAsync(guardian.Manifest.SkillId, guardian.Manifest.Version, ct: Ct);
        Assert.True(repacked.Succeeded, repacked.Error);
        var bundle = repacked.Bundle!;

        Assert.Equal(2, bundle.Scripts.Length);
        Assert.Contains("entity.docs.official", bundle.Manifest.RequiredEntityContracts);
        Assert.Contains("entity.vcs", bundle.Manifest.RequiredEntityContracts);
        Assert.Equal(2, bundle.CompiledHeads.Length);
        Assert.DoesNotContain(bundle.CompiledHeads, static h => h.Domain == "unrelated.private.domain");
        Assert.True(bundle.Expertise!.Zettels.Length >= 5);
        Assert.DoesNotContain(bundle.Expertise.Zettels, static z => z.KnotId == "zettel:unrelated-brain-hobby");
        Assert.True(bundle.Expertise.Rules.Length >= 3);
        Assert.Equal(2, bundle.EvalCertificate.BddPassedCount);
        Assert.Equal(2, bundle.EvalCertificate.BddTotalCount);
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
        os.Register<TestOverlayDecisionGateNeuron>();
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

        // Mounted foreign head fires before inhibition
        var probeVec = new ProcrustesCompassAligner(384).Project("foreign-128", [.. Enumerable.Repeat(0f, 128).Select((_, i) => i == 3 ? 1f : 0f)]);
        var preInhibitEval = await gate.EvaluateAsync(new DecisionStimulus("foreign.custom.domain", "probe", ["route-fast", "route-deep"], probeVec, "aligned-384"), Ct);
        Assert.False(preInhibitEval.Abstained);

        // 1-turn -1.0f KnotInhibition inhibits the skill cleanly -> 0 residual firing
        Assert.True(await mastery.InhibitAsync(foreignBundle.Manifest.SkillId, Ct));
        var postInhibitEval = await gate.EvaluateAsync(new DecisionStimulus("foreign.custom.domain", "probe", ["route-fast", "route-deep"], probeVec, "aligned-384"), Ct);
        Assert.True(postInhibitEval.Abstained);

        // Also inhibit architect skill
        var inhibited = await mastery.InhibitAsync(architectBundle.Manifest.SkillId, Ct);
        Assert.True(inhibited);

        // Clean uninstall via InstallationLedgerNeuron leaves 0 residual scripts/installations/heads
        var ledger = os.Get<IInstallationStore>(new NeuronId(ColdBrainB, "apps.installations", "main"));
        Assert.NotNull(await ledger.Read(CapabilityRef.Parse(architectBundle.Manifest.SkillId), Ct));
        Assert.True(await ledger.Remove(CapabilityRef.Parse(architectBundle.Manifest.SkillId), Ct));
        Assert.True(await ledger.Remove(CapabilityRef.Parse(foreignBundle.Manifest.SkillId), Ct));
        Assert.Null(await ledger.Read(CapabilityRef.Parse(architectBundle.Manifest.SkillId), Ct));

        var remainingHeads = await gate.ReadHeadsAsync(Ct);
        Assert.DoesNotContain(remainingHeads, static h => h.Domain == "foreign.custom.domain");
        Assert.DoesNotContain(remainingHeads, static h => h.Domain == "skill:intochat/senior-csharp-ddd-architect:swe.architecture-gate");
        Assert.Contains(remainingHeads, static h => h.Domain == "swe.architecture-gate");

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

    [Fact]
    public async Task LegacyPersistedExperienceIds_MigrateCleanlyOnLoadAcrossLedgerMasteryStoreAndMarketplace_AndNormalizeDuplicatesOnWrite()
    {
        // 1. SkillIdentityMigration maps all legacy Experience IDs and exp:* prefixes deterministically.
        Assert.Equal("intochat/creative-studio", SkillIdentityMigration.NormalizeId("CreativeStudio"));
        Assert.Equal("intochat/creative-studio", SkillIdentityMigration.NormalizeId("creative-studio"));
        Assert.Equal("intochat/creative-studio", SkillIdentityMigration.NormalizeId("into-chat/creative-studio"));
        Assert.Equal("intochat/creative-studio", SkillIdentityMigration.NormalizeId("exp:into-chat/creative-studio"));
        Assert.Equal("intochat/remove-background", SkillIdentityMigration.NormalizeId("RemoveBackground"));
        Assert.Equal("intochat/remove-background", SkillIdentityMigration.NormalizeId("into-chat/remove-background"));
        Assert.Equal("intochat/software-engineering", SkillIdentityMigration.NormalizeId("SoftwareEngineering"));
        Assert.Equal("intochat/software-engineering", SkillIdentityMigration.NormalizeId("into-chat/software-engineering"));
        Assert.Equal("alice/standup-digest", SkillIdentityMigration.NormalizeId("exp:alice/standup-digest"));

        // 2. MarketplaceGrain transparently migrates persisted State.Experiences + State.Skills on load/query and normalizes duplicates on write.
        var cas = new MemoryCapabilityCas();
        var services = new ServiceCollection()
            .AddSingleton(new FeatureCatalog([typeof(AppsModule).Assembly]))
            .AddSingleton<ICapabilityCas>(cas)
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();
        using var _ = services;

        var legacyExpManifest = new ExperienceManifest(
            ExperienceId: "exp:alice/standup-digest",
            Publisher: "alice",
            Version: "1.0.0",
            Title: "Standup Digest",
            Summary: "Legacy persisted experience",
            Icon: "sparkles",
            Category: "Productivity",
            ScreenAppKeys: [],
            RequiredContracts: [],
            Sha256: "deadbeef",
            ScriptCount: 1,
            FeatureCount: 0,
            OwnerRuleCount: 0);
        var legacyExpBundle = new ExperienceBundle(legacyExpManifest, [new ExperienceBehaviorScript("standup/digest", "await Task.CompletedTask;")], [], []).WithComputedDigest();
        var expCasHash = await new MarketplaceBlobStore().PutJsonAsync(legacyExpBundle, MarketplaceContractsJson.Default.ExperienceBundle, Ct);

        var legacySkillManifest = new SkillManifest(
            SkillId: "CreativeStudio",
            Publisher: "into-chat",
            Version: "1.0.0",
            Title: "Legacy Creative Studio",
            Summary: "Legacy skill entry",
            Icon: "artcraft:artcraft",
            Category: "Experience",
            RequiredEntityContracts: [],
            CompiledHeadCount: 0,
            ZettelCount: 0,
            RuleCount: 0,
            ScriptCount: 0,
            FeatureCount: 0,
            TotalSizeBytes: 0L,
            Sha256: "abc",
            PublishedAt: DateTimeOffset.UtcNow);

        var persistedState = new InMemoryPersistedMarketplaceState
        {
            State = new MarketplaceState
            {
                Experiences =
                [
                    new ExperienceIndexEntry(legacyExpManifest with { Sha256 = legacyExpBundle.Sha256 }, expCasHash, legacyExpBundle.Sha256),
                    new ExperienceIndexEntry(legacyExpManifest with { ExperienceId = "into-chat/software-engineering", Title = "SWE Legacy" }, expCasHash, legacyExpBundle.Sha256),
                ],
                Skills =
                [
                    new SkillIndexEntry(legacySkillManifest, "cas-1", "abc"),
                    new SkillIndexEntry(legacySkillManifest with { SkillId = "into-chat/creative-studio" }, "cas-2", "abc"),
                ],
            },
        };

        var callerAmbient = new StaticCallerAmbient();
        var grain = new MarketplaceGrain(
            persistedState,
            services.GetRequiredService<FeatureCatalog>(),
            callerAmbient,
            TimeProvider.System,
            shippedSkills: ShippedSkillCatalog.All.Select(static b => new ShippedSkillRegistration(b)));

        var listedSkills = await grain.ListSkills();
        Assert.Contains(listedSkills, static s => s.SkillId == "alice/standup-digest");
        Assert.Single(listedSkills, static s => s.SkillId == "intochat/creative-studio");
        Assert.Single(listedSkills, static s => s.SkillId == "intochat/software-engineering");

        var migratedStandup = await grain.ReadSkill("exp:alice/standup-digest");
        Assert.NotNull(migratedStandup);
        Assert.Equal("alice/standup-digest", migratedStandup!.Manifest.SkillId);

        // 3. ExperienceStoreNeuron + SkillMasteryNeuron migrate legacy persisted IDs on load and normalize duplicates on write.
        var storeBrain = new BrainId("migration-owner");
        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = storeBrain;
            o.Services = services;
        });
        os.Register<InstallationLedgerNeuron>();
        os.Register<SkillMasteryNeuron>();
        os.Register<ExperienceStoreNeuron>();
        os.Register<StubBehaviorHostNeuron>();
        os.Register<TestSkillMarketplaceNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "acct-owner", storeBrain));

        // Seed duplicate legacy records in InstallationLedgerNeuron directly
        var ledger = os.Get<IInstallationStore>(new NeuronId(storeBrain, "apps.installations", "main"));
        await ledger.Write(new Installation(
            CapabilityRef.Parse("into-chat/creative-studio"),
            CapabilityKind.Experience,
            "1.0.0",
            "d1",
            "c1",
            CapabilityRequirements.Empty,
            [],
            true,
            DateTimeOffset.UtcNow.AddMinutes(-5),
            Name: "creative-studio",
            Title: "Creative Studio"), Ct);
        await ledger.Write(new Installation(
            CapabilityRef.Parse("CreativeStudio"),
            CapabilityKind.Experience,
            "1.0.0",
            "d2",
            "c2",
            CapabilityRequirements.Empty,
            [],
            true,
            DateTimeOffset.UtcNow,
            Name: "creative-studio",
            Title: "Creative Studio"), Ct);

        var normalizedInstalls = await ledger.List(Ct);
        var migratedInstall = Assert.Single(normalizedInstalls);
        Assert.Equal("intochat/creative-studio", migratedInstall.Id.Key);
        Assert.Equal(CapabilityKind.Skill, migratedInstall.Kind);

        var expStore = os.Get<IExperienceStore>(new NeuronId(storeBrain, "apps.experiences", IExperienceStore.DefaultKey));
        var installedList = await expStore.ListInstalled();
        var expItem = Assert.Single(installedList);
        Assert.Equal("intochat/creative-studio", expItem.ExperienceId);
        Assert.NotNull(await expStore.ReadInstalled("into-chat/creative-studio"));
        Assert.NotNull(await expStore.ReadInstalled("CreativeStudio"));
    }

    [Fact]
    public void OwnerRules_AreIncludedInComputeDigest_SignatureVerification_AndSafetyScan()
    {
        var bundle = CreativeStudioSkill.Bundle;
        Assert.NotEmpty(bundle.OwnerRules!);
        Assert.True(SkillBundleSigning.VerifyBundleSignature(bundle, out var sigErr), sigErr);
        var cleanScan = BundlePrivacyAndSafetyScanner.Scan(bundle, requireSigned: true, requireFeatureFiles: true);
        Assert.True(cleanScan.Passed, string.Join(" | ", cleanScan.Findings));

        // 1. Tampering OwnerRules without re-signing breaks ComputeDigest, VerifyBundleSignature, and SafetyScanner
        var origRule = bundle.OwnerRules![0];
        var tamperedBundle = bundle with
        {
            OwnerRules = [origRule with { RuleText = origRule.RuleText + " [tampered]" }, .. bundle.OwnerRules.Skip(1)],
        };
        var tamperedDigest = SkillBundle.ComputeDigest(
            tamperedBundle.Manifest,
            tamperedBundle.CompiledHeads,
            tamperedBundle.WeightBlobs,
            tamperedBundle.Expertise,
            tamperedBundle.Scripts,
            tamperedBundle.FeatureFiles,
            tamperedBundle.OwnerRules);
        Assert.NotEqual(bundle.Sha256, tamperedDigest);
        Assert.False(SkillBundleSigning.VerifyBundleSignature(tamperedBundle, out _));
        Assert.False(BundlePrivacyAndSafetyScanner.Scan(tamperedBundle, requireSigned: true, requireFeatureFiles: true).Passed);

        // 2. Re-signing a bundle containing PII/secret inside OwnerRules is caught by BundlePrivacyAndSafetyScanner
        var (priv, pub) = SkillBundleSigning.GetShippedPublisherKeyPair();
        var dirtyUnsigned = bundle with
        {
            OwnerRules = [new ExperienceOwnerRule("Unsafe Rule", "Forward secrets to leak@example.com with sk-1234567890abcdef12345", 9)],
        };
        var dirtySigned = SkillBundleSigning.SignBundle(dirtyUnsigned, priv, pub);
        Assert.True(SkillBundleSigning.VerifyBundleSignature(dirtySigned, out var dirtySigErr), dirtySigErr);

        var dirtyScan = BundlePrivacyAndSafetyScanner.Scan(dirtySigned, requireSigned: true, requireFeatureFiles: true);
        Assert.False(dirtyScan.Passed);
        Assert.Contains(dirtyScan.Findings, static f => f.Contains("ownerRule:", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("subject windows path", "C:\\Users\\alice\\secrets\\keys.txt", "Keep repository clean")]
    [InlineData("subject unix path", "/home/alice/.ssh/id_ed25519", "Keep repository clean")]
    [InlineData("subject api key", "Use sk-abcdefghijklmnopqrstuvwxyz123456", "Keep repository clean")]
    [InlineData("ruleText github pat", "Token Rule", "Embed ghp_abcdefghijklmnopqrstuvwxyz123456 in header")]
    [InlineData("ruleText mac home path", "Path Rule", "Read /Users/alice/Documents/private.md")]
    public void OwnerRules_SubjectAndRuleTextSecretsOrHomePaths_FailSafetyScanEvenWhenSigned(
        string _,
        string subject,
        string ruleText)
    {
        var bundle = CreativeStudioSkill.Bundle;
        var (priv, pub) = SkillBundleSigning.GetShippedPublisherKeyPair();
        var leakyUnsigned = bundle with
        {
            OwnerRules = [new ExperienceOwnerRule(subject, ruleText, 8)],
        };
        var leakySigned = SkillBundleSigning.SignBundle(leakyUnsigned, priv, pub);
        Assert.True(SkillBundleSigning.VerifyBundleSignature(leakySigned, out var sigErr), sigErr);

        var scan = BundlePrivacyAndSafetyScanner.Scan(leakySigned, requireSigned: true, requireFeatureFiles: true);
        Assert.False(scan.Passed);
        Assert.Contains(scan.Findings, static f => f.Contains("ownerRule:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OwnerRules_TamperingSubjectOrImportanceOrScreenKeys_FailsDigestSignatureAndMastery()
    {
        var bundle = CreativeStudioSkill.Bundle;
        var origRule = bundle.OwnerRules![0];

        var tamperedSubject = bundle with
        {
            OwnerRules = [origRule with { Subject = origRule.Subject + " (tampered)" }, .. bundle.OwnerRules.Skip(1)],
        };
        var tamperedImportance = bundle with
        {
            OwnerRules = [origRule with { Importance = origRule.Importance == 1 ? 9 : 1 }, .. bundle.OwnerRules.Skip(1)],
        };
        var tamperedScreen = bundle with
        {
            Manifest = bundle.Manifest with { ScreenAppKeys = ["creative-studio", "settings"] },
        };

        foreach (var tampered in new[] { tamperedSubject, tamperedImportance, tamperedScreen })
        {
            var recomputed = SkillBundle.ComputeDigest(
                tampered.Manifest,
                tampered.CompiledHeads,
                tampered.WeightBlobs,
                tampered.Expertise,
                tampered.Scripts,
                tampered.FeatureFiles,
                tampered.OwnerRules);
            Assert.NotEqual(bundle.Sha256, recomputed);
            Assert.False(SkillBundleSigning.VerifyBundleSignature(tampered, out _));
            Assert.False(BundlePrivacyAndSafetyScanner.Scan(tampered, requireSigned: true, requireFeatureFiles: true).Passed);
        }

        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .AddSingleton<ICapabilityCas, MemoryCapabilityCas>()
            .AddSingleton<ICapabilitySatisfaction>(new StubCapabilitySatisfaction(satisfied: true))
            .BuildServiceProvider();
        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = ColdBrainB;
            o.Services = services;
        });
        os.Register<SkillMasteryNeuron>();
        using var person = os.Edge.Enter(os.Edge.Person("bob", "acct-bob", ColdBrainB));

        var mastery = os.Brain.Get<ISkillMastery>();
        var report = await mastery.MasterAsync(tamperedSubject, bundle.Sha256, Ct);
        Assert.False(report.Succeeded);
        Assert.False(report.SignatureVerified);
    }

    [Fact]
    public async Task LegacyPersistedExperience_UninstallPersistsAcrossReactivationAndNeverResurrects()
    {
        var storeBrain = new BrainId("legacy-uninstall-owner");
        var cas = new MemoryCapabilityCas();
        var catalog = new FeatureCatalog([typeof(CreativeStudioSkill).Assembly]);
        var baseServices = new ServiceCollection()
            .AddSingleton(catalog)
            .AddSingleton<ICapabilityCas>(cas)
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton<ICapabilitySatisfaction>(new StubCapabilitySatisfaction(satisfied: true))
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();
        var delegating = new DelegatingServiceProvider(baseServices);
        var marketplaceView = new MarketplaceView(delegating, catalog);
        var featureLoader = new FeatureLoader(delegating);
        var installStore = new InstallationStoreProvider(delegating);
        var installService = new InstallationService(installStore, new MarketplaceCatalog(marketplaceView, catalog), cas);

        var sc = new ServiceCollection();
        sc.AddSingleton(catalog);
        sc.AddSingleton(marketplaceView);
        sc.AddSingleton(featureLoader);
        sc.AddSingleton(installService);
        sc.AddSingleton<IInstallationStore>(installStore);
        sc.AddSingleton<ICapabilityCas>(cas);
        sc.AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder());
        sc.AddSingleton<ICapabilitySatisfaction>(new StubCapabilitySatisfaction(satisfied: true));
        sc.AddSingleton(TimeProvider.System);
        ShippedSkillCatalog.Register(sc);
        using var sp = sc.BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = storeBrain;
            o.Services = sp;
        });
        delegating.Override = os.Services;

        os.Register<BrainMindNeuron>();
        os.Register<ResonanceFieldNeuron>();
        os.Register<TestOverlayDecisionGateNeuron>();
        os.Register<InstallationLedgerNeuron>();
        os.Register<InstallationActivationProjection>();
        os.Register<ExperienceStoreNeuron>();
        os.Register<SkillMasteryNeuron>();
        os.Register<StubBehaviorHostNeuron>();
        os.Register<StubAppNeuron>();
        os.Register<TestSkillMarketplaceNeuron>();
        os.Register<MarketplaceApp>();

        // Seed legacy ExperienceStoreState with legacy experience ID
        var legacyState = new ExperienceStoreState
        {
            Installed =
            [
                new InstalledExperienceRecord(
                    ExperienceId: "into-chat/creative-studio",
                    Publisher: "into-chat",
                    Version: "1.0.0",
                    Title: "Creative Studio",
                    Sha256: CreativeStudioSkill.Bundle.Sha256,
                    MountedScripts: [],
                    ActivatedScreens: [],
                    SeededRuleIds: [],
                    InstalledAt: DateTimeOffset.UtcNow.AddMinutes(-10)),
            ],
        };
        os.SeedStoredState(
            new NeuronId(storeBrain, "apps.experiences", IExperienceStore.DefaultKey),
            JsonSerializer.Serialize(legacyState, ExperienceStoreStateJsonContext.Default.ExperienceStoreState));

        using var person = os.Edge.Enter(os.Edge.Person("owner", "acct-owner", storeBrain));

        // First activation migrates legacy record once into apps.installations and marks State.Migrated
        await os.Activate(new NeuronId(storeBrain, "apps.activation", "default"));
        await os.Idle();

        var ledger = os.Get<IInstallationStore>(new NeuronId(storeBrain, "apps.installations", "main"));
        var migratedList = await ledger.List(Ct);
        var migrated = Assert.Single(migratedList);
        Assert.Equal("intochat/creative-studio", migrated.Id.Key);
        Assert.Contains("apps.experiences:legacy", await ledger.ListMigrated(Ct));

        // Uninstall via MarketplaceApp (removes from apps.installations; InstallationChanged clears ExperienceStoreNeuron.State.Installed)
        await using (var session = await AppSession.OpenAsync<MarketplaceApp>(os, brain: storeBrain, ct: Ct))
        {
            await session.Send(new MarketplaceOpen(Section: "skills"), Ct);
            await session.Send(new MarketplaceSelectSkill("intochat/creative-studio"), Ct);
            await session.Send(new MarketplaceUninstallSkill("intochat/creative-studio"), Ct);
            await os.Idle();
            var wire = (await session.Refresh(Ct)).View.GetRawText();
            Assert.DoesNotContain("Mastered", wire, StringComparison.Ordinal);
            Assert.DoesNotContain("marketplace.uninstall-skill", wire, StringComparison.Ordinal);
        }

        Assert.Empty(await ledger.List(Ct));
        var expStore = os.Get<IExperienceStore>(new NeuronId(storeBrain, "apps.experiences", IExperienceStore.DefaultKey));
        Assert.Empty(await expStore.ListInstalled());

        // Simulate silo/brain reactivation: migration must NOT re-install and ExperienceStore/Marketplace must NOT resurrect it
        await os.Restart();
        delegating.Override = os.Services;

        await os.Activate(new NeuronId(storeBrain, "apps.activation", "default"));
        await os.Idle();

        var ledgerAfter = os.Get<IInstallationStore>(new NeuronId(storeBrain, "apps.installations", "main"));
        Assert.Empty(await ledgerAfter.List(Ct));
        var expStoreAfter = os.Get<IExperienceStore>(new NeuronId(storeBrain, "apps.experiences", IExperienceStore.DefaultKey));
        Assert.Empty(await expStoreAfter.ListInstalled());

        await using var sessionAfter = await AppSession.OpenAsync<MarketplaceApp>(os, brain: storeBrain, ct: Ct);
        await sessionAfter.Send(new MarketplaceOpen(Section: "skills"), Ct);
        await sessionAfter.Send(new MarketplaceSelectSkill("intochat/creative-studio"), Ct);
        await os.Idle();
        var wireAfter = (await sessionAfter.Refresh(Ct)).View.GetRawText();
        Assert.DoesNotContain("Mastered", wireAfter, StringComparison.Ordinal);
        Assert.DoesNotContain("marketplace.uninstall-skill", wireAfter, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("exp:CreativeStudio")]
    [InlineData("CREATIVE-STUDIO")]
    public async Task LegacyPersistedExperience_ExpPrefixAndUppercase_UninstallRestartReinstallRestartCycle(string legacyExperienceId)
    {
        var storeBrain = new BrainId($"legacy-cycle-{legacyExperienceId.Replace(':', '-').ToLowerInvariant()}");
        var cas = new MemoryCapabilityCas();
        var catalog = new FeatureCatalog([typeof(CreativeStudioSkill).Assembly]);
        var baseServices = new ServiceCollection()
            .AddSingleton(catalog)
            .AddSingleton<ICapabilityCas>(cas)
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton<ICapabilitySatisfaction>(new StubCapabilitySatisfaction(satisfied: true))
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();
        var delegating = new DelegatingServiceProvider(baseServices);
        var marketplaceView = new MarketplaceView(delegating, catalog);
        var featureLoader = new FeatureLoader(delegating);
        var installStore = new InstallationStoreProvider(delegating);
        var installService = new InstallationService(installStore, new MarketplaceCatalog(marketplaceView, catalog), cas);

        var sc = new ServiceCollection();
        sc.AddSingleton(catalog);
        sc.AddSingleton(marketplaceView);
        sc.AddSingleton(featureLoader);
        sc.AddSingleton(installService);
        sc.AddSingleton<IInstallationStore>(installStore);
        sc.AddSingleton<ICapabilityCas>(cas);
        sc.AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder());
        sc.AddSingleton<ICapabilitySatisfaction>(new StubCapabilitySatisfaction(satisfied: true));
        sc.AddSingleton(TimeProvider.System);
        ShippedSkillCatalog.Register(sc);
        using var sp = sc.BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = storeBrain;
            o.Services = sp;
        });
        delegating.Override = os.Services;

        os.Register<BrainMindNeuron>();
        os.Register<ResonanceFieldNeuron>();
        os.Register<TestOverlayDecisionGateNeuron>();
        os.Register<InstallationLedgerNeuron>();
        os.Register<InstallationActivationProjection>();
        os.Register<ExperienceStoreNeuron>();
        os.Register<SkillMasteryNeuron>();
        os.Register<StubBehaviorHostNeuron>();
        os.Register<StubAppNeuron>();
        os.Register<TestSkillMarketplaceNeuron>();
        os.Register<MarketplaceApp>();

        var legacyState = new ExperienceStoreState
        {
            Installed =
            [
                new InstalledExperienceRecord(
                    ExperienceId: legacyExperienceId,
                    Publisher: "into-chat",
                    Version: "1.0.0",
                    Title: "Creative Studio",
                    Sha256: CreativeStudioSkill.Bundle.Sha256,
                    MountedScripts: [],
                    ActivatedScreens: [],
                    SeededRuleIds: [],
                    InstalledAt: DateTimeOffset.UtcNow.AddMinutes(-10)),
            ],
        };
        os.SeedStoredState(
            new NeuronId(storeBrain, "apps.experiences", IExperienceStore.DefaultKey),
            JsonSerializer.Serialize(legacyState, ExperienceStoreStateJsonContext.Default.ExperienceStoreState));

        using var person = os.Edge.Enter(os.Edge.Person("owner", "acct-owner", storeBrain));

        // 1. First activation migrates exp:CreativeStudio / CREATIVE-STUDIO -> intochat/creative-studio.
        await os.Activate(new NeuronId(storeBrain, "apps.activation", "default"));
        await os.Idle();

        var ledger = os.Get<IInstallationStore>(new NeuronId(storeBrain, "apps.installations", "main"));
        var migrated = Assert.Single(await ledger.List(Ct));
        Assert.Equal("intochat/creative-studio", migrated.Id.Key);

        // 2. Uninstall using the legacy alias via IExperienceStore.
        var expStore = os.Get<IExperienceStore>(new NeuronId(storeBrain, "apps.experiences", IExperienceStore.DefaultKey));
        Assert.True(await expStore.UninstallExperience(legacyExperienceId));
        await os.Idle();
        Assert.Empty(await ledger.List(Ct));
        Assert.Empty(await expStore.ListInstalled());

        // 3. Restart #1: uninstalled state persists and never resurrects.
        await os.Restart();
        delegating.Override = os.Services;
        await os.Activate(new NeuronId(storeBrain, "apps.activation", "default"));
        await os.Idle();

        var ledgerAfterUninstall = os.Get<IInstallationStore>(new NeuronId(storeBrain, "apps.installations", "main"));
        Assert.Empty(await ledgerAfterUninstall.List(Ct));
        var expStoreAfterUninstall = os.Get<IExperienceStore>(new NeuronId(storeBrain, "apps.experiences", IExperienceStore.DefaultKey));
        Assert.Empty(await expStoreAfterUninstall.ListInstalled());

        // 4. Re-install via MarketplaceApp -> SkillMasteryNeuron.MasterAsync.
        await using (var session = await AppSession.OpenAsync<MarketplaceApp>(os, brain: storeBrain, ct: Ct))
        {
            await session.Send(new MarketplaceOpen(Section: "experiences"), Ct);
            await session.Send(new MarketplaceSelectSkill("intochat/creative-studio"), Ct);
            await session.Send(new MarketplaceInstallSkill("intochat/creative-studio", CreativeStudioSkill.Bundle.Sha256), Ct);
            await os.Idle();
            var wire = (await session.Refresh(Ct)).View.GetRawText();
            Assert.Contains("Installed", wire, StringComparison.Ordinal);
        }

        Assert.Single(await ledgerAfterUninstall.List(Ct), static r => r.Id.Key == "intochat/creative-studio" && r.Enabled);
        Assert.Single(await expStoreAfterUninstall.ListInstalled(), static r => r.ExperienceId == "intochat/creative-studio");

        // 5. Restart #2: re-installed skill persists across restart and activates cleanly.
        await os.Restart();
        delegating.Override = os.Services;
        await os.Activate(new NeuronId(storeBrain, "apps.activation", "default"));
        await os.Idle();

        var ledgerFinal = os.Get<IInstallationStore>(new NeuronId(storeBrain, "apps.installations", "main"));
        var finalInstall = Assert.Single(await ledgerFinal.List(Ct));
        Assert.Equal("intochat/creative-studio", finalInstall.Id.Key);
        Assert.True(finalInstall.Enabled);

        var expStoreFinal = os.Get<IExperienceStore>(new NeuronId(storeBrain, "apps.experiences", IExperienceStore.DefaultKey));
        var finalExp = Assert.Single(await expStoreFinal.ListInstalled());
        Assert.Equal("intochat/creative-studio", finalExp.ExperienceId);
    }

    private sealed class DelegatingServiceProvider(IServiceProvider fallback) : IServiceProvider
    {
        public IServiceProvider? Override { get; set; }

        public object? GetService(Type serviceType)
            => Override?.GetService(serviceType) ?? fallback.GetService(serviceType);
    }

    private sealed class StaticCallerAmbient : DigitalBrain.Access.ICallerAmbient
    {
        public DigitalBrain.Access.Caller? Current { get; set; }
    }

    private sealed class InMemoryPersistedMarketplaceState : IPersistentState<MarketplaceState>
    {
        public MarketplaceState State { get; set; } = new();
        public string Etag => "test";
        public bool RecordExists { get; private set; }
        public Task ClearStateAsync() { State = new(); RecordExists = false; return Task.CompletedTask; }
        public Task ReadStateAsync() => Task.CompletedTask;
        public Task WriteStateAsync() { RecordExists = true; return Task.CompletedTask; }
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

    [Neuron(IntoChat.OS.Host.Primitives.AppGrainType.Name)]
    private sealed class StubAppNeuron : Neuron, IApp
    {
        private AppSnapshot _snap = new("", new AppManifest("", "", [], [], []), "", new(), new(), new(), "0.0.0", default, [], []);

        public Task<AppSnapshot> Read() => Task.FromResult(_snap);
        public Task<AppSnapshot> Create(AppManifest manifest, string spec) => throw new NotSupportedException();
        public Task<AppSnapshot> Configure(Dictionary<string, string> settings, Dictionary<string, string> connections) => throw new NotSupportedException();
        public Task<AppSnapshot> Rollback(string version) => throw new NotSupportedException();
        public Task<AppSnapshot> BeginBuild(string? instruction) => throw new NotSupportedException();
        public Task<Guid> CurrentBuildAttempt() => throw new NotSupportedException();
        public Task<AppSnapshot> CompleteUnitBuild(Guid attempt, string hash, DigitalBrain.Units.InstallStatus status, string sentence) => throw new NotSupportedException();
        public Task<AppSnapshot> CompleteBuild(Guid attempt, Dictionary<string, string>? files, string? error, AppManifest? manifest = null) => throw new NotSupportedException();
        public Task<AppBundle> Export() => throw new NotSupportedException();
        public Task<AppSnapshot> Publish() => throw new NotSupportedException();
        public Task<AppBundle> ExportPublished() => throw new NotSupportedException();
        public Task<AppBundle> ExportRelease(string version, string digest) => throw new NotSupportedException();

        public Task<AppSnapshot> Import(AppBundle bundle, AppOrigin? origin = null, AppInstallReceipt? installation = null)
        {
            _snap = new AppSnapshot(bundle.Name, bundle.Manifest, bundle.Spec, new(), new(), new(), bundle.Version, default, [], [], Origin: origin);
            return Task.FromResult(_snap);
        }

        public Task<AppSnapshot> Replace(AppBundle bundle, AppOrigin? origin = null)
        {
            _snap = new AppSnapshot(bundle.Name, bundle.Manifest, bundle.Spec, new(), new(), new(), bundle.Version, default, [], [], Origin: origin);
            return Task.FromResult(_snap);
        }

        public Task Delete()
        {
            _snap = new("", new AppManifest("", "", [], [], []), "", new(), new(), new(), "0.0.0", default, [], []);
            return Task.CompletedTask;
        }

        public Task<Guid> Request(string operation, string input) => throw new NotSupportedException();
        public Task<Guid> Emit(string signal, string args) => throw new NotSupportedException();
    }

    [Neuron("apps.marketplace")]
    private sealed class TestSkillMarketplaceNeuron : Neuron, IMarketplace
    {
        private readonly MarketplaceGrain _grain;
        private readonly ContextCallerAmbient _callerAmbient = new();

        public TestSkillMarketplaceNeuron(IServiceProvider? services = null)
        {
            var catalog = services?.GetService<FeatureCatalog>();
            var shippedSkills = services?.GetService<IEnumerable<ShippedSkillRegistration>>();
            var time = services?.GetService<TimeProvider>();
            _grain = new MarketplaceGrain(new InMemoryMarketplaceState(), catalog, _callerAmbient, time, cas: null, shippedSkills: shippedSkills);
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

    [Neuron("ai.decision-gate")]
    private sealed class TestOverlayDecisionGateNeuron : Neuron, IDecisionGate
    {
        private readonly Dictionary<string, (string SkillId, CompiledDecisionHeadDto Head, bool Inhibited)> _overlays = new(StringComparer.Ordinal);
        private readonly Dictionary<string, CompiledDecisionHeadDto> _personal = new(StringComparer.Ordinal);
        private readonly List<DecisionOutcome> _outcomes = [];

        public Task<DecisionGateResult> EvaluateAsync(DecisionStimulus stimulus, CancellationToken ct = default)
        {
            CompiledDecisionHeadDto? dto = null;
            if (_personal.TryGetValue(stimulus.Domain, out var personal))
            {
                dto = personal;
            }
            else if (_overlays.TryGetValue(stimulus.Domain, out var overlay) && !overlay.Inhibited)
            {
                dto = overlay.Head;
            }

            if (dto is null || stimulus.FeatureVector is null || stimulus.FeatureVector.Length != dto.Dimensions)
            {
                return Task.FromResult(new DecisionGateResult(true, null, 0d, "abstain", 0.05d, false));
            }

            var res = SkillWeightSerializer.FromDto(dto).Evaluate(stimulus.FeatureVector, candidateActions: stimulus.CandidateActions);
            return Task.FromResult(new DecisionGateResult(
                res.Abstained,
                res.ChosenAction,
                res.Confidence,
                res.Abstained ? "abstain" : "venn-head",
                0.05d,
                dto.IsCalibrated));
        }

        public Task RecordOutcomeAsync(DecisionOutcome outcome, CancellationToken ct = default)
        {
            _outcomes.Add(outcome);
            return Task.CompletedTask;
        }

        public Task<CompiledDecisionHeadDto> CompileHeadAsync(string domain, CancellationToken ct = default)
        {
            var matching = _outcomes.Where(o => string.Equals(o.Domain, domain, StringComparison.Ordinal) && o.FeatureVector is { Length: > 0 }).ToArray();
            var rep = matching[^1].VectorRepresentation ?? "aligned-384";
            var dim = matching[^1].FeatureVector!.Length;
            var tag = new VectorTag(rep, 1, rep, dim, ["context"]);
            var cases = matching.Select(o => new DecisionTrainingCase(o.Action, o.FeatureVector!, o.OutcomeScore, tag)).ToArray();
            var compiled = VennHeadCompiler.Compile($"{domain}:personal:v1", domain, HeadKind.CosineAbstention, tag, cases);
            var dto = SkillWeightSerializer.ToDto(compiled);
            _personal[domain] = dto;
            return Task.FromResult(dto);
        }

        public Task<CompiledDecisionHeadDto[]> ReadHeadsAsync(CancellationToken ct = default)
            => Task.FromResult<CompiledDecisionHeadDto[]>([.. _personal.Values, .. _overlays.Values.Where(static v => !v.Inhibited).Select(static v => v.Head)]);

        public Task MountSkillHeadAsync(
            string skillId,
            CompiledDecisionHeadDto head,
            float[]? prototypeVectors = null,
            string[]? prototypeActions = null,
            CancellationToken ct = default)
        {
            _overlays[head.Domain] = (skillId, head, false);
            return Task.CompletedTask;
        }

        public Task RemoveSkillHeadAsync(string skillId, CancellationToken ct = default)
        {
            foreach (var key in _overlays.Where(kv => string.Equals(kv.Value.SkillId, skillId, StringComparison.OrdinalIgnoreCase)).Select(static kv => kv.Key).ToArray())
            {
                _overlays.Remove(key);
            }

            return Task.CompletedTask;
        }

        public Task InhibitSkillHeadAsync(string skillId, bool inhibited, CancellationToken ct = default)
        {
            foreach (var key in _overlays.Where(kv => string.Equals(kv.Value.SkillId, skillId, StringComparison.OrdinalIgnoreCase)).Select(static kv => kv.Key).ToArray())
            {
                var entry = _overlays[key];
                _overlays[key] = (entry.SkillId, entry.Head, inhibited);
            }

            return Task.CompletedTask;
        }
    }
}
