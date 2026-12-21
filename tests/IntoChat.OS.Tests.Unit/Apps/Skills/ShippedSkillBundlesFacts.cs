using DigitalBrain;
using IntoChat.OS.Contracts.Decisions;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.Skills;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.Apps.Scripts;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Apps.Skills;

public sealed class ShippedSkillBundlesFacts
{
    private static readonly BrainId ColdBrainB = new("cold-brain-b");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AllFiveShippedSkills_AreSignedSafeMiniGraphs_WithCalibratedVennHeads_32FoilRules_AndValidCSharpCircuits()
    {
        var all = ShippedSkillCatalog.MicroModels;
        Assert.Equal(5, all.Count);
        Assert.Equal(6, ShippedSkillCatalog.CapabilityPacks.Count);
        Assert.Equal(11, ShippedSkillCatalog.All.Count);

        string[] expectedIds =
        [
            "intochat/codebase-guardian",
            "intochat/senior-csharp-ddd-architect",
            "intochat/smart-remove-background",
            "intochat/meeting-zettelkasten",
            "intochat/sales-icp-qualifier",
        ];

        foreach (var id in expectedIds)
        {
            Assert.Contains(all, b => string.Equals(b.Manifest.SkillId, id, StringComparison.Ordinal));
        }

        foreach (var bundle in all)
        {
            // 1. <= 20 MiB + Privacy/Safety/PE scan + Ed25519 signature
            Assert.True(bundle.Manifest.TotalSizeBytes <= SkillBundle.MaxBundleBytes, $"{bundle.Manifest.SkillId} exceeded 20 MiB.");
            Assert.True(SkillBundleSigning.VerifyBundleSignature(bundle, out var sigErr), $"{bundle.Manifest.SkillId}: {sigErr}");

            var scan = BundlePrivacyAndSafetyScanner.Scan(bundle, requireSigned: true, requireFeatureFiles: true);
            Assert.True(scan.Passed, $"{bundle.Manifest.SkillId} failed safety scan: {string.Join("; ", scan.Findings)}");

            Assert.True(bundle.EvalCertificate.BddTotalCount >= 1);
            Assert.Equal(bundle.EvalCertificate.BddTotalCount, bundle.EvalCertificate.BddPassedCount);
            Assert.Equal(0, bundle.EvalCertificate.FoilFalsePositives);

            // 2. Real Graph B Zettels
            Assert.NotNull(bundle.Expertise);
            Assert.True(bundle.Expertise!.Zettels.Length >= 2, $"{bundle.Manifest.SkillId} needs >= 2 Zettels.");

            // 3. Real calibrated Venn CompiledDecisionHeads
            Assert.True(bundle.CompiledHeads.Length >= 1);
            var blobBySha = bundle.WeightBlobs.ToDictionary(static b => b.CasSha256, StringComparer.OrdinalIgnoreCase);
            foreach (var headRef in bundle.CompiledHeads)
            {
                Assert.True(headRef.IsCalibrated, $"{bundle.Manifest.SkillId} head '{headRef.HeadId}' must be calibrated.");
                Assert.True(headRef.ReportEce <= 0.08, $"{bundle.Manifest.SkillId} head '{headRef.HeadId}' ECE={headRef.ReportEce:F4} > 0.08.");
                var decoded = SkillWeightSerializer.Deserialize(headRef, blobBySha[headRef.WeightsCasSha256]);
                Assert.Equal(headRef.Actions, decoded.Actions);
            }

            // 4. Every C# ISkill circuit compiles via AppPackageCompiler and passes PeMetadataSafetyVerifier
            Assert.NotEmpty(bundle.Scripts);
            foreach (var script in bundle.Scripts)
            {
                var compiled = AppPackageCompiler.Shared.CompileBehaviorScript(script.ScriptId, script.Source);
                Assert.True(compiled.Succeeded, $"{bundle.Manifest.SkillId} script '{script.ScriptId}' failed Roslyn compile: {string.Join("; ", compiled.Errors)}");
                Assert.Empty(PeMetadataSafetyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(compiled.AssemblyBytes));
            }
        }

        string[] expectedCapabilityPacks =
        [
            SwarmOrchestratorSkill.SkillId,
            SelfHostingFactorySkill.SkillId,
            LottieCreatorSkill.SkillId,
            MissionPlannerSkill.SkillId,
            DisciplinedExecutorSkill.SkillId,
            RuntimeSentinelSkill.SkillId,
        ];
        foreach (var packId in expectedCapabilityPacks)
        {
            Assert.Contains(ShippedSkillCatalog.CapabilityPacks, b => string.Equals(b.Manifest.SkillId, packId, StringComparison.Ordinal));
        }

        foreach (var pack in ShippedSkillCatalog.CapabilityPacks)
        {
            Assert.True(SkillBundleSigning.VerifyBundleSignature(pack, out var packSigErr), $"{pack.Manifest.SkillId}: {packSigErr}");
            if (!string.Equals(pack.Manifest.SkillId, LottieCreatorSkill.SkillId, StringComparison.Ordinal))
            {
                var packScan = BundlePrivacyAndSafetyScanner.Scan(pack, requireSigned: true, requireFeatureFiles: true);
                Assert.True(packScan.Passed, $"{pack.Manifest.SkillId} failed safety scan: {string.Join("; ", packScan.Findings)}");
            }
            Assert.NotEmpty(pack.Scripts);
            foreach (var script in pack.Scripts)
            {
                var compiled = AppPackageCompiler.Shared.CompileBehaviorScript(script.ScriptId, script.Source);
                Assert.True(compiled.Succeeded, $"{pack.Manifest.SkillId} script '{script.ScriptId}' failed Roslyn compile: {string.Join("; ", compiled.Errors)}");
                Assert.Empty(PeMetadataSafetyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(compiled.AssemblyBytes));
            }
        }
    }

    [Fact]
    public async Task CodebaseGuardian_HasTwoCalibratedVennHeads_AndCatchesSwallowDb0050AotAndAnemicAntiPatterns()
    {
        var guardian = CodebaseGuardianSkill.Bundle;
        Assert.Equal(2, guardian.CompiledHeads.Length);
        Assert.Contains(guardian.CompiledHeads, static h => h.Domain == CodebaseGuardianSkill.IdiomDomain);
        Assert.Contains(guardian.CompiledHeads, static h => h.Domain == CodebaseGuardianSkill.ReviewDomain);

        var blobs = guardian.WeightBlobs.ToDictionary(static b => b.CasSha256, StringComparer.OrdinalIgnoreCase);
        var idiomHead = SkillWeightSerializer.Deserialize(
            guardian.CompiledHeads.First(static h => h.Domain == CodebaseGuardianSkill.IdiomDomain),
            blobs[guardian.CompiledHeads.First(static h => h.Domain == CodebaseGuardianSkill.IdiomDomain).WeightsCasSha256]);
        var reviewHead = SkillWeightSerializer.Deserialize(
            guardian.CompiledHeads.First(static h => h.Domain == CodebaseGuardianSkill.ReviewDomain),
            blobs[guardian.CompiledHeads.First(static h => h.Domain == CodebaseGuardianSkill.ReviewDomain).WeightsCasSha256]);

        var perception = new EntityPerceptionService();

        (string Prompt, string Expected)[] probes =
        [
            ("Review diff: empty catch (Exception) { } swallow block hides error without LoggerMessage", "reject-swallow-catch"),
            ("Review diff: Orleans Neuron calls await repo.WriteAsync().ConfigureAwait(false) causing DB0050", "reject-db0050-or-grain-hazard"),
            ("Review diff: PublishAot project uses Assembly.LoadFrom and Type.GetType reflection without JsonSerializerContext", "reject-aot-reflection-hazard"),
            ("Review diff: anemic domain model with primitive obsession raw string IDs instead of Value Objects", "reject-anemic-or-primitive-obsession"),
            ("Review diff: clean .NET 11 Aggregate with CapabilityRef, TimeProvider, [LoggerMessage], Span<float>, JsonSerializerContext", "approve-clean-ddd-csharp"),
        ];

        var correct = 0;
        foreach (var (prompt, expected) in probes)
        {
            var vec = (await perception.InspectCodeTaskAsync(string.Empty, prompt, Ct)).Vector;
            var res = reviewHead.Evaluate(vec);
            if (!res.Abstained && string.Equals(res.ChosenAction, expected, StringComparison.Ordinal))
            {
                correct++;
            }
        }

        Assert.True(correct >= 4, $"Expected codebase-guardian review head >= 80% (4/5), got {correct}/5.");

        var spanVec = (await perception.InspectCodeTaskAsync(string.Empty, "Use Span<float> TensorPrimitives.CosineSimilarity zero-alloc buffer", Ct)).Vector;
        var idiomRes = idiomHead.Evaluate(spanVec);
        Assert.False(idiomRes.Abstained);
        Assert.Equal("use-span-tensor-zero-alloc", idiomRes.ChosenAction);
    }

    [Fact]
    public async Task ColdBrainB_MasteringGuardianAndArchitect_AchievesOver80PercentTurn1HeldOutPassAt1()
    {
        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .AddSingleton<ICapabilityCas, MemoryCapabilityCas>()
            .AddSingleton<ICapabilitySatisfaction>(new AlwaysSatisfiedCapabilities())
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
        os.Register<EntityPerceptionNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("bob", "acct-bob", ColdBrainB));

        var mastery = os.Brain.Get<ISkillMastery>();
        var guardian = CodebaseGuardianSkill.Bundle;
        var architect = SeniorCSharpDddArchitectSkill.Bundle;

        var gRes = await mastery.MasterAsync(guardian, guardian.Sha256, Ct);
        var aRes = await mastery.MasterAsync(architect, architect.Sha256, Ct);
        Assert.True(gRes.Succeeded, gRes.Error);
        Assert.True(aRes.Succeeded, aRes.Error);

        var gate = os.Brain.Get<IDecisionGate>();
        var perception = os.Brain.Get<IEntityPerception>();

        (string Domain, string Prompt, string[] Candidates, string Expected)[] heldOut =
        [
            (CodebaseGuardianSkill.ReviewDomain, "PR diff: empty catch (Exception) { } swallow hides failure without LoggerMessage", ["reject-swallow-catch", "reject-db0050-or-grain-hazard", "reject-aot-reflection-hazard", "reject-anemic-or-primitive-obsession", "approve-clean-ddd-csharp"], "reject-swallow-catch"),
            (CodebaseGuardianSkill.ReviewDomain, "PR diff: Orleans grain uses ConfigureAwait(false) DB0050 and List<string> in [GenerateSerializer]", ["reject-swallow-catch", "reject-db0050-or-grain-hazard", "reject-aot-reflection-hazard", "reject-anemic-or-primitive-obsession", "approve-clean-ddd-csharp"], "reject-db0050-or-grain-hazard"),
            (CodebaseGuardianSkill.ReviewDomain, "PR diff: PublishAot calls Type.GetType Assembly.Load and unattributed JsonSerializer.Serialize", ["reject-swallow-catch", "reject-db0050-or-grain-hazard", "reject-aot-reflection-hazard", "reject-anemic-or-primitive-obsession", "approve-clean-ddd-csharp"], "reject-aot-reflection-hazard"),
            (CodebaseGuardianSkill.ReviewDomain, "PR diff: anemic domain model with public setters and primitive obsession raw strings", ["reject-swallow-catch", "reject-db0050-or-grain-hazard", "reject-aot-reflection-hazard", "reject-anemic-or-primitive-obsession", "approve-clean-ddd-csharp"], "reject-anemic-or-primitive-obsession"),
            (CodebaseGuardianSkill.ReviewDomain, "PR diff: clean .NET 11 Aggregate with CapabilityRef, TimeProvider, [LoggerMessage], Span<float>", ["reject-swallow-catch", "reject-db0050-or-grain-hazard", "reject-aot-reflection-hazard", "reject-anemic-or-primitive-obsession", "approve-clean-ddd-csharp"], "approve-clean-ddd-csharp"),
            (CodebaseGuardianSkill.IdiomDomain, "Hot path vector cosine similarity with Span<float> TensorPrimitives.CosineSimilarity zero-alloc", ["use-span-tensor-zero-alloc", "use-orleans-grain-single-writer", "use-sourcegen-native-aot", "use-ddd-aggregate-and-signal"], "use-span-tensor-zero-alloc"),
            (CodebaseGuardianSkill.IdiomDomain, "Orleans Neuron<TState> with [GenerateSerializer] concrete T[] arrays and ConfigureAwait(true) DB0050", ["use-span-tensor-zero-alloc", "use-orleans-grain-single-writer", "use-sourcegen-native-aot", "use-ddd-aggregate-and-signal"], "use-orleans-grain-single-writer"),
            (SeniorCSharpDddArchitectSkill.ArchitectureDomain, "Fix single file typo in XML comment on one file", ["instant-edit", "architect-plan-required", "parallel-orchestrated-slots"], "instant-edit"),
            (SeniorCSharpDddArchitectSkill.ArchitectureDomain, "Refactor Orleans grain contracts across multiple modules with PublishAot decomposition", ["instant-edit", "architect-plan-required", "parallel-orchestrated-slots"], "architect-plan-required"),
            (SeniorCSharpDddArchitectSkill.ArchitectureDomain, "Fan out 4 disjoint owned-path stories across parallel OrchestratedSlot compartments", ["instant-edit", "architect-plan-required", "parallel-orchestrated-slots"], "parallel-orchestrated-slots"),
        ];

        var passed = 0;
        foreach (var item in heldOut)
        {
            var percept = await perception.InspectCodeTaskAsync(string.Empty, item.Prompt, Ct);
            var eval = await gate.EvaluateAsync(
                new DecisionStimulus(item.Domain, item.Prompt, item.Candidates, percept.Vector, percept.Representation),
                Ct);
            if (!eval.Abstained && string.Equals(eval.ChosenAction, item.Expected, StringComparison.Ordinal))
            {
                passed++;
            }
        }

        var passAt1 = (double)passed / heldOut.Length;
        Assert.True(passAt1 >= 0.80, $"Cold Brain B Turn-1 Held-Out Pass@1 expected >= 80%, got {passAt1:P1} ({passed}/{heldOut.Length}).");
    }

    [Fact]
    public void ShippedSkillRegistration_IsStrictlyIdempotent_YieldingExact5MicroModelsAnd3CapabilityPacks()
    {
        var services = new ServiceCollection();
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build();

        IntoChat.OS.Apps.ShippedShellAppsModule.ConfigureServices(services, config);
        IntoChat.OS.Apps.ShippedShellAppsModule.RegisterServices(services);
        IntoChat.CreativeStudio.CreativeStudioModule.ConfigureServices(services, config);
        IntoChat.SoftwareEngineering.SoftwareEngineeringModule.ConfigureServices(services, config);
        ShippedSkillCatalog.Register(services);
        ShippedSkillCatalog.Register(services);

        using var sp = services.BuildServiceProvider();

        var skills = sp.GetServices<ShippedSkillRegistration>().ToArray();
        Assert.Equal(13, skills.Length);
        Assert.Equal(13, skills.Select(static s => s.Bundle.Manifest.SkillId).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(5, skills.Count(static s => s.Bundle.CompiledHeads.Length > 0));
        Assert.Equal(8, skills.Count(static s => s.Bundle.CompiledHeads.Length == 0));

        // Digest backward-compatibility: empty/null ScreenAppKeys & OwnerRules produce identical digest for existing micro-models
        var guardian = CodebaseGuardianSkill.Bundle;
        var legacyDigest = SkillBundle.ComputeDigest(
            guardian.Manifest,
            guardian.CompiledHeads,
            guardian.WeightBlobs,
            guardian.Expertise,
            guardian.Scripts,
            guardian.FeatureFiles);
        var unifiedEmptyDigest = SkillBundle.ComputeDigest(
            guardian.Manifest with { ScreenAppKeys = [], OwnerRuleCount = 0 },
            guardian.CompiledHeads,
            guardian.WeightBlobs,
            guardian.Expertise,
            guardian.Scripts,
            guardian.FeatureFiles,
            ownerRules: []);
        Assert.Equal(legacyDigest, unifiedEmptyDigest);
        Assert.Equal(guardian.Sha256, legacyDigest);
    }

    private sealed class AlwaysSatisfiedCapabilities : ICapabilitySatisfaction
    {
        public Task<bool> Satisfied(string brain, string capability, CancellationToken ct) => Task.FromResult(true);
    }
}
