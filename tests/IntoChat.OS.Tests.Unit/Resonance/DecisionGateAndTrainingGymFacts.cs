using System.Diagnostics;
using DigitalBrain;
using DigitalBrain.Decisions;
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
using IntoChat.OS.Modules.AI.SystemOne;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Installations;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Resonance;

public sealed class DecisionGateAndTrainingGymFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Neuron("ai.systemone")]
    private sealed class CountingSystemOneNeuron : Neuron, ISystemOne
    {
        public int AskCalls { get; private set; }

        public Task<SystemOneResult> Ask(SystemOneRequest request, CancellationToken ct = default)
        {
            AskCalls++;
            var answers = new Dictionary<string, SystemOneAnswer>(StringComparer.Ordinal);
            foreach (var (key, q) in request.Questions)
            {
                if (q is SystemOneQuestion.Choice choice && choice.Criteria.Count > 0)
                {
                    var chosen = request.State.Contains("white", StringComparison.OrdinalIgnoreCase)
                        && choice.Criteria.ContainsKey("fast-white-mask")
                        ? "fast-white-mask"
                        : choice.Criteria.Keys.First();
                    answers[key] = new SystemOneAnswer.Choice(
                        chosen,
                        new Dictionary<string, double>(StringComparer.Ordinal) { [chosen] = 0.92 },
                        Confidence: 0.92);
                }
            }

            return Task.FromResult(new SystemOneResult("stub-jev", answers, 16, 4));
        }

        public Task<ConversationRouteDecision> RouteConversationAsync(ConversationRouteRequest request, CancellationToken ct = default)
            => Task.FromResult(new ConversationRouteDecision("DirectInoTurn", "ino", 0.9, "stub-jev"));
    }

    [Fact]
    public async Task DecisionGate_EscalatesColdToSystemOne_RecordsOutcomes_CompilesHead_ThenServesVennHeadUnderHalfMs()
    {
        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<CountingSystemOneNeuron>();
        os.Register<DecisionGateNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var gate = os.Brain.Get<IDecisionGate>();
        const string domain = "photocraft.remove-bg.strategy";
        string[] candidates = ["fast-white-mask", "neural-matting"];

        // Cold first call escalates to ISystemOne WITHOUT mutating DecisionGate state ([ReadOnlyCall])
        var cold = await gate.EvaluateAsync(new DecisionStimulus(domain, "isolated product on white studio backdrop", candidates, AllowEscalation: true), Ct);
        Assert.False(cold.Abstained);
        Assert.Equal("fast-white-mask", cold.ChosenAction);
        Assert.Equal("jev-escalation", cold.Source);
        Assert.Empty(await gate.ReadHeadsAsync(Ct));

        // Publish explicit outcomes to record state and compile the head
        for (var i = 0; i < 6; i++)
        {
            await gate.RecordOutcomeAsync(
                new DecisionOutcome(
                    domain,
                    i % 2 == 0 ? $"white studio product photo #{i}" : $"complex outdoor street portrait #{i}",
                    i % 2 == 0 ? "fast-white-mask" : "neural-matting",
                    1.0),
                Ct);
        }

        var compiledHead = await gate.CompileHeadAsync(domain, Ct);
        Assert.Equal(domain, compiledHead.Domain);
        Assert.Equal(64, compiledHead.WeightsSha256.Length);

        // Warm JIT then assert < 0.5 ms Venn fast path with zero escalation
        var probe = new DecisionStimulus(domain, "white studio product photo #0", candidates);
        _ = await gate.EvaluateAsync(probe, Ct);

        var sw = Stopwatch.StartNew();
        var warm = await gate.EvaluateAsync(probe, Ct);
        sw.Stop();

        Assert.False(warm.Abstained);
        Assert.Equal("fast-white-mask", warm.ChosenAction);
        Assert.Equal("venn-head", warm.Source);
        Assert.True(sw.Elapsed.TotalMilliseconds < 2.0, $"Expected fast Grain call, measured {sw.Elapsed.TotalMilliseconds:F4} ms (head-eval={warm.ElapsedMs:F4} ms).");
        Assert.True(warm.ElapsedMs < 0.5, $"Expected internal DecisionGate head evaluation < 0.5 ms, measured {warm.ElapsedMs:F4} ms.");

        // Also exercise [On] DecisionStimulus signal handler
        await os.Brain.Publish(new DecisionStimulus(domain, "white studio product photo #2", candidates), Ct);
        var heads = await gate.ReadHeadsAsync(Ct);
        Assert.Single(heads);
    }

    [Fact]
    public async Task TrainingGym_TrainsEpoch_AndEvaluatesHeldOutReportWithFrozenWeights()
    {
        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<CountingSystemOneNeuron>();
        os.Register<DecisionGateNeuron>();
        os.Register<EntityPerceptionNeuron>();
        os.Register<BrainMindNeuron>();
        os.Register<ResonanceFieldNeuron>();
        os.Register<TrainingGymNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var gym = os.Brain.Get<ITrainingGym>();
        var gate = os.Brain.Get<IDecisionGate>();

        var foilPrompts = Enumerable.Range(0, 32)
            .Select(i => $"Unrelated culinary sourdough baking sourdough fermentation query #{i}")
            .ToArray();

        var episodes = new List<CurriculumEpisode>();
        for (var i = 0; i < 24; i++)
        {
            var split = i < 18
                ? CurriculumSplit.Train
                : (i < 21 ? CurriculumSplit.Selection : CurriculumSplit.HeldOutReport);
            var isAot = i % 2 == 0;
            episodes.Add(new CurriculumEpisode(
                EpisodeId: $"ep-{i}",
                Domain: "swe.architecture-gate",
                Split: split,
                Prompt: isAot
                    ? $"Deploy PublishAot Orleans multi-project cluster #{i}"
                    : $"Rename local private field in single csproj #{i}",
                ProjectSlug: null,
                ExpectedOracleSpecJson: $$"""{"ExpectedAction":"{{(isAot ? "architect-plan-required" : "instant-edit")}}","CandidateActions":["architect-plan-required","instant-edit"]}""",
                FoilPrompts: split == CurriculumSplit.HeldOutReport && i == 21 ? foilPrompts : null));
        }

        // Cold Epoch 0 EvaluateHeldOut must keep DecisionGate completely unmutated and report System1OffloadRatio=0, Tokens > 0
        var coldScorecard = await gym.EvaluateHeldOut(epoch: 0, [.. episodes], Ct);
        Assert.Empty(await gate.ReadHeadsAsync(Ct));
        Assert.Equal(0.0, coldScorecard.System1OffloadRatio);
        Assert.True(coldScorecard.MeanTokensPerTask > 0.0);

        var scorecard = await gym.RunEpoch(epoch: 1, [.. episodes], Ct);
        Assert.Equal(1, scorecard.Epoch);
        Assert.True(scorecard.HeldOutPassAt1 >= 0.5, $"Expected HeldOutPassAt1 >= 0.5, got {scorecard.HeldOutPassAt1:F3}.");
        Assert.Equal(0, scorecard.CounterfactualFoilFalsePositives);

        var headsBeforeFreeze = await gate.ReadHeadsAsync(Ct);
        Assert.Single(headsBeforeFreeze);
        Assert.Equal("Rank16BilinearAwr", headsBeforeFreeze[0].HeadKind);
        var shaBefore = headsBeforeFreeze[0].WeightsSha256;

        // Held-out evaluation must freeze learning completely (no new head weights or version drift) & reject all 32 foils
        var frozenScorecard = await gym.EvaluateHeldOut(epoch: 2, [.. episodes], Ct);
        var headsAfterFreeze = await gate.ReadHeadsAsync(Ct);

        Assert.Equal(shaBefore, headsAfterFreeze[0].WeightsSha256);
        Assert.Equal(0, frozenScorecard.CounterfactualFoilFalsePositives);
        Assert.True(frozenScorecard.MeanLatencyMs < 1.0, $"Expected MeanLatencyMs < 1.0 ms, got {frozenScorecard.MeanLatencyMs:F4} ms.");

        var allScorecards = await gym.ReadScorecards(Ct);
        Assert.Equal(3, allScorecards.Length);
        Assert.Equal(0, allScorecards[0].Epoch);
        Assert.Equal(1, allScorecards[1].Epoch);
        Assert.Equal(2, allScorecards[2].Epoch);
    }

    [Fact]
    public async Task ResonanceField_OneTurnInhibitionSwitch_RetiresRuleImmediately()
    {
        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<BrainMindNeuron>();
        os.Register<ResonanceFieldNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));
        var resonance = os.Brain.Get<IResonanceField>();

        const string ruleId = "rule:L1:build-release";
        await resonance.Observe(
            new KnotObservation(
                PrimaryKnotId: ruleId,
                Modality: KnotModality.StablePattern,
                ContentCasSha256: null,
                EnvironmentAnchor: "swe/build",
                TiedKnotIds: ["knot:dotnet", "knot:release"],
                OutcomeScore: 1.0f,
                Summary: "Run dotnet build Release"),
            Ct);

        var inhibitedEdges = await resonance.Inhibit(
            new KnotInhibition(
                TriggerKnotId: "knot:dotnet",
                RetiredKnotIds: [ruleId],
                Weight: -1.0f,
                Reason: "User rejected rule in 1 turn"),
            Ct);
        Assert.True(inhibitedEdges >= 1);
    }

    [Fact]
    public async Task DecisionGate_SkillOverlay_MountsExactCalibratedHead_InhibitsImmediately_AndRemovesWithZeroPollution()
    {
        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<CountingSystemOneNeuron>();
        os.Register<DecisionGateNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));
        var gate = os.Brain.Get<IDecisionGate>();

        // 1. Seed a personal domain head first so we can verify SkillOverlay NEVER overwrites personal heads
        const string personalDomain = "personal.domain";
        for (var i = 0; i < 4; i++)
        {
            await gate.RecordOutcomeAsync(
                new DecisionOutcome(personalDomain, $"personal sample {i}", i % 2 == 0 ? "keep" : "skip", 1.0),
                Ct);
        }

        var personalHead = await gate.CompileHeadAsync(personalDomain, Ct);

        // 2. Compile a calibrated external skill head independently (with zero retraining inside DecisionGateNeuron)
        const int dim = 384;
        const string skillDomain = "skill.overlay.triage";
        var embedder = new HybridMemoryEmbedder();
        var fastVec = HybridMemoryEmbedder.LocalDeterministicEmbed("triage urgent fast lane priority ticket");
        var slowVec = HybridMemoryEmbedder.LocalDeterministicEmbed("triage deferred standard backlog maintenance");

        var tag = new VectorTag("deterministic-384", 1, "aligned-384", dim, ["context"]);
        var cases = new List<DecisionTrainingCase>(64);
        for (var i = 0; i < 32; i++)
        {
            cases.Add(new DecisionTrainingCase("fast-lane", fastVec, 1.0, tag));
            cases.Add(new DecisionTrainingCase("standard-lane", slowVec, 1.0, tag));
        }

        var compiled = VennHeadCompiler.Compile("skill-head-1", skillDomain, HeadKind.CosineAbstention, tag, cases, abstentionThreshold: 0.45f);
        var dto = new CompiledDecisionHeadDto(
            compiled.HeadId,
            compiled.Domain,
            compiled.Kind.ToString(),
            compiled.Tag.Encoder,
            compiled.Tag.ReaderRevision,
            compiled.Tag.Representation,
            compiled.Tag.Dimensions,
            compiled.Actions,
            compiled.Weights,
            compiled.Biases,
            compiled.Temperature,
            compiled.AbstentionThreshold,
            compiled.ReportEce,
            compiled.IsCalibrated,
            compiled.WeightsSha256);

        var protoVectors = new float[2 * dim];
        fastVec.CopyTo(protoVectors.AsSpan(0, dim));
        slowVec.CopyTo(protoVectors.AsSpan(dim, dim));
        string[] protoActions = ["fast-lane", "standard-lane"];

        await gate.MountSkillHeadAsync("pkg/triage-skill", dto, protoVectors, protoActions, Ct);

        // ReadHeadsAsync returns personal head + mounted active skill head with exact unmutated SHA256
        var headsAfterMount = await gate.ReadHeadsAsync(Ct);
        Assert.Equal(2, headsAfterMount.Length);
        Assert.Contains(headsAfterMount, h => h.Domain == personalDomain && h.WeightsSha256 == personalHead.WeightsSha256);
        Assert.Contains(headsAfterMount, h => h.Domain == skillDomain && h.WeightsSha256 == dto.WeightsSha256);

        // Zero-shot evaluation hits mounted skill overlay via "venn-head" (< 0.5ms)
        var hit = await gate.EvaluateAsync(new DecisionStimulus(skillDomain, "triage urgent fast lane priority ticket", [], fastVec, "aligned-384"), Ct);
        Assert.False(hit.Abstained);
        Assert.Equal("fast-lane", hit.ChosenAction);
        Assert.Equal("venn-head", hit.Source);
        Assert.True(hit.ElapsedMs < 0.5, $"Expected skill overlay Venn head < 0.5 ms, measured {hit.ElapsedMs:F4} ms.");

        // 3. Inhibit skill head -> immediately stops firing and disappears from ReadHeadsAsync (personal head untouched)
        await gate.InhibitSkillHeadAsync("pkg/triage-skill", inhibited: true, Ct);
        var headsWhileInhibited = await gate.ReadHeadsAsync(Ct);
        Assert.Single(headsWhileInhibited);
        Assert.Equal(personalDomain, headsWhileInhibited[0].Domain);

        var inhibitedEval = await gate.EvaluateAsync(new DecisionStimulus(skillDomain, "triage urgent fast lane priority ticket", [], fastVec, "aligned-384"), Ct);
        Assert.True(inhibitedEval.Abstained, "Inhibited skill overlay head must abstain immediately.");

        // Un-inhibit restores exact head firing
        await gate.InhibitSkillHeadAsync("pkg/triage-skill", inhibited: false, Ct);
        var restoredEval = await gate.EvaluateAsync(new DecisionStimulus(skillDomain, "triage urgent fast lane priority ticket", [], fastVec, "aligned-384"), Ct);
        Assert.False(restoredEval.Abstained);
        Assert.Equal("fast-lane", restoredEval.ChosenAction);

        // 4. RemoveSkillHeadAsync leaves zero residual pollution while keeping personal head intact
        await gate.RemoveSkillHeadAsync("pkg/triage-skill", Ct);
        var headsAfterRemove = await gate.ReadHeadsAsync(Ct);
        Assert.Single(headsAfterRemove);
        Assert.Equal(personalDomain, headsAfterRemove[0].Domain);

        var removedEval = await gate.EvaluateAsync(new DecisionStimulus(skillDomain, "triage urgent fast lane priority ticket", [], fastVec, "aligned-384"), Ct);
        Assert.True(removedEval.Abstained, "Removed skill overlay head must leave zero residual pollution.");
        _ = embedder;
    }

    [Fact]
    public async Task DecisionGate_RecordOutcomeWithReceipt_NormalizesCodebaseGuardianAlias_AndTriggersColdStartThenIntervalRecompile()
    {
        var embedder = new HybridMemoryEmbedder();
        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(embedder)
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<BrainMindNeuron>();
        os.Register<ResonanceFieldNeuron>();
        os.Register<DecisionGateNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "acct-owner", OwnerBrain));

        var perception = new IntoChat.OS.Modules.AI.Perception.EntityPerceptionService();
        var gate = os.Brain.Get<IDecisionGate>(IDecisionGate.DefaultKey);

        // Mount a skill overlay whose domain uses the "codebase-guardian" shorthand/alias
        const int dim = 768;
        const string p0Text = "PR diff: empty catch (Exception) { } swallow hides failure";
        const string p1Text = "Orleans Neuron<TState> with ConfigureAwait(true) DB0050 and T[] arrays";
        var p0Vec = (await perception.InspectCodeTaskAsync(string.Empty, p0Text, Ct)).Vector;
        var p1Vec = (await perception.InspectCodeTaskAsync(string.Empty, p1Text, Ct)).Vector;
        var prototypeVectors = new float[2 * dim];
        Array.Copy(p0Vec, 0, prototypeVectors, 0, dim);
        Array.Copy(p1Vec, 0, prototypeVectors, dim, dim);

        var skillHead = new CompiledDecisionHeadDto(
            HeadId: "skill:intochat/codebase-guardian:head",
            Domain: "codebase-guardian",
            HeadKind: "LinearSoftmax",
            VectorTagProfile: "code-stack-768",
            ReaderRevision: 1,
            Representation: "code-stack-768",
            Dimensions: dim,
            Actions: ["reject-swallow-catch", "use-orleans-grain-single-writer"],
            Weights: prototypeVectors,
            Biases: [0f, 0f],
            Temperature: 1.0f,
            AbstentionThreshold: 0.35f,
            ReportEce: 0.05,
            IsCalibrated: true,
            WeightsSha256: "test-sha-guardian");

        await gate.MountSkillHeadAsync("intochat/codebase-guardian", skillHead, prototypeVectors, skillHead.Actions, Ct);

        // Outcomes on "intochat/codebase-guardian" normalize identically to "codebase-guardian":
        // Outcomes 1 & 2 do NOT recompile yet; outcome 3 hits ColdStartAutoCompileMinOutcomes (3) and compiles a calibrated head!
        var r1 = await gate.RecordOutcomeWithReceiptAsync(new DecisionOutcome(
            Domain: "intochat/codebase-guardian",
            ContextText: p0Text,
            Action: "reject-swallow-catch",
            OutcomeScore: 1.0,
            FeatureVector: null,
            VectorRepresentation: "code-stack-768"), Ct);
        Assert.False(r1.TriggeredRecompile);

        var r2 = await gate.RecordOutcomeWithReceiptAsync(new DecisionOutcome(
            Domain: "codebase-guardian",
            ContextText: p1Text,
            Action: "use-orleans-grain-single-writer",
            OutcomeScore: 1.0,
            FeatureVector: null,
            VectorRepresentation: "code-stack-768"), Ct);
        Assert.False(r2.TriggeredRecompile);

        var r3 = await gate.RecordOutcomeWithReceiptAsync(new DecisionOutcome(
            Domain: "intochat/codebase-guardian",
            ContextText: p0Text,
            Action: "reject-swallow-catch",
            OutcomeScore: 1.0,
            FeatureVector: null,
            VectorRepresentation: "code-stack-768"), Ct);
        Assert.True(r3.TriggeredRecompile);
        Assert.Equal(1, r3.AutoCompileVersion);
        Assert.Equal(0, r3.OutcomesSinceCompile);
        Assert.NotNull(r3.CompiledHeadId);

        // Subsequent 7 outcomes do not trigger periodic recompile yet; the 8th (AutoRecompileInterval = 8) triggers AutoCompileVersion = 2!
        for (var i = 1; i <= 7; i++)
        {
            var rMid = await gate.RecordOutcomeWithReceiptAsync(new DecisionOutcome(
                Domain: i % 2 == 0 ? "codebase-guardian" : "intochat/codebase-guardian",
                ContextText: i % 2 == 0 ? p1Text : p0Text,
                Action: i % 2 == 0 ? "use-orleans-grain-single-writer" : "reject-swallow-catch",
                OutcomeScore: 1.0,
                FeatureVector: null,
                VectorRepresentation: "code-stack-768"), Ct);
            Assert.False(rMid.TriggeredRecompile);
            Assert.Equal(i, rMid.OutcomesSinceCompile);
        }

        var rRecompile = await gate.RecordOutcomeWithReceiptAsync(new DecisionOutcome(
            Domain: "intochat/codebase-guardian",
            ContextText: p1Text,
            Action: "use-orleans-grain-single-writer",
            OutcomeScore: 1.0,
            FeatureVector: null,
            VectorRepresentation: "code-stack-768"), Ct);
        Assert.True(rRecompile.TriggeredRecompile);
        Assert.Equal(2, rRecompile.AutoCompileVersion);
        Assert.Equal(0, rRecompile.OutcomesSinceCompile);
    }

    [Fact]
    public async Task DecisionGate_NegativeInhibitionThenPositiveReinforcement_WithNullAndEmptyFeatureVectors_SuppressesInhibitedAction()
    {
        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .AddSingleton<ICapabilityCas, MemoryCapabilityCas>()
            .AddSingleton<ICapabilitySatisfaction>(new AlwaysSatisfiedCapabilities())
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<BrainMindNeuron>();
        os.Register<ResonanceFieldNeuron>();
        os.Register<DecisionGateNeuron>();
        os.Register<EntityPerceptionNeuron>();
        os.Register<DocumentationEntityRouterNeuron>();
        os.Register<InstallationLedgerNeuron>();
        os.Register<InstallationActivationProjection>();
        os.Register<SkillMasteryNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "acct-owner", OwnerBrain));

        var mastery = os.Brain.Get<ISkillMastery>();
        var guardian = CodebaseGuardianSkill.Bundle;
        Assert.True((await mastery.MasterAsync(guardian, guardian.Sha256, Ct)).Succeeded);

        var gate = os.Brain.Get<IDecisionGate>(IDecisionGate.DefaultKey);
        var perception = os.Brain.Get<IEntityPerception>(IEntityPerception.DefaultKey);
        const string prompt = "Review diff: empty catch (Exception) { } swallow hides failure in custom analyzer";
        var percept = await perception.InspectCodeTaskAsync(string.Empty, prompt, Ct);
        string[] candidates =
        [
            "reject-swallow-catch",
            "reject-db0050-or-grain-hazard",
            "reject-aot-reflection-hazard",
            "reject-anemic-or-primitive-obsession",
            "approve-clean-ddd-csharp",
        ];

        // Baseline: CodebaseGuardianSkill predicts "reject-swallow-catch"
        var beforeEval = await gate.EvaluateAsync(
            new DecisionStimulus("csharp.review-and-antipattern-gate", prompt, candidates, percept.Vector, percept.Representation),
            Ct);
        Assert.False(beforeEval.Abstained);
        Assert.Equal("reject-swallow-catch", beforeEval.ChosenAction);

        // Record -1.0 inhibition (with null FeatureVector) followed by +1.0 reinforcement (with empty [] FeatureVector)
        var r1 = await gate.RecordOutcomeWithReceiptAsync(new DecisionOutcome(
            Domain: "intochat/codebase-guardian",
            ContextText: prompt,
            Action: "reject-swallow-catch",
            OutcomeScore: -1.0,
            FeatureVector: null), Ct);
        Assert.False(r1.TriggeredRecompile);

        var r2 = await gate.RecordOutcomeWithReceiptAsync(new DecisionOutcome(
            Domain: "intochat/codebase-guardian",
            ContextText: prompt,
            Action: "approve-clean-ddd-csharp",
            OutcomeScore: 1.0,
            FeatureVector: []), Ct);
        Assert.False(r2.TriggeredRecompile);

        var r3 = await gate.RecordOutcomeWithReceiptAsync(new DecisionOutcome(
            Domain: "intochat/codebase-guardian",
            ContextText: prompt,
            Action: "approve-clean-ddd-csharp",
            OutcomeScore: 1.0,
            FeatureVector: null), Ct);
        Assert.True(r3.TriggeredRecompile);
        Assert.Equal(1, r3.AutoCompileVersion);

        // Evaluate after recompile: must resolve personal head and suppress inhibited "reject-swallow-catch"
        var afterEval = await gate.EvaluateAsync(
            new DecisionStimulus("csharp.review-and-antipattern-gate", prompt, candidates, percept.Vector, percept.Representation),
            Ct);
        Assert.False(afterEval.Abstained);
        Assert.Equal("venn-head", afterEval.Source);
        Assert.NotEqual("reject-swallow-catch", afterEval.ChosenAction);
        Assert.Equal("approve-clean-ddd-csharp", afterEval.ChosenAction);
    }

    [Fact]
    public async Task DecisionGate_MixedSubDomainAndSkillDomainOutcomes_ResolvesLatestCompiledHead()
    {
        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .AddSingleton<ICapabilityCas, MemoryCapabilityCas>()
            .AddSingleton<ICapabilitySatisfaction>(new AlwaysSatisfiedCapabilities())
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<BrainMindNeuron>();
        os.Register<ResonanceFieldNeuron>();
        os.Register<DecisionGateNeuron>();
        os.Register<EntityPerceptionNeuron>();
        os.Register<DocumentationEntityRouterNeuron>();
        os.Register<InstallationLedgerNeuron>();
        os.Register<InstallationActivationProjection>();
        os.Register<SkillMasteryNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "acct-owner", OwnerBrain));

        var mastery = os.Brain.Get<ISkillMastery>();
        var guardian = CodebaseGuardianSkill.Bundle;
        Assert.True((await mastery.MasterAsync(guardian, guardian.Sha256, Ct)).Succeeded);

        var gate = os.Brain.Get<IDecisionGate>(IDecisionGate.DefaultKey);
        var perception = os.Brain.Get<IEntityPerception>(IEntityPerception.DefaultKey);
        const string prompt = "Review diff: empty catch (Exception) { } swallow hides failure in custom analyzer";
        var percept = await perception.InspectCodeTaskAsync(string.Empty, prompt, Ct);
        string[] candidates =
        [
            "reject-swallow-catch",
            "reject-db0050-or-grain-hazard",
            "reject-aot-reflection-hazard",
            "reject-anemic-or-primitive-obsession",
            "approve-clean-ddd-csharp",
        ];

        // Phase 1: 3 outcomes recorded directly against sub-domain "csharp.review-and-antipattern-gate" favoring "reject-swallow-catch"
        for (var i = 0; i < 3; i++)
        {
            _ = await gate.RecordOutcomeWithReceiptAsync(new DecisionOutcome(
                Domain: "csharp.review-and-antipattern-gate",
                ContextText: prompt,
                Action: "reject-swallow-catch",
                OutcomeScore: 1.0), Ct);
        }

        // Phase 2: user corrects via skill-level domain "intochat/codebase-guardian" (-1.0 reject-swallow-catch, +1.0 approve-clean-ddd-csharp)
        _ = await gate.RecordOutcomeWithReceiptAsync(new DecisionOutcome(
            Domain: "intochat/codebase-guardian",
            ContextText: prompt,
            Action: "reject-swallow-catch",
            OutcomeScore: -1.0), Ct);
        _ = await gate.RecordOutcomeWithReceiptAsync(new DecisionOutcome(
            Domain: "intochat/codebase-guardian",
            ContextText: prompt,
            Action: "approve-clean-ddd-csharp",
            OutcomeScore: 1.0), Ct);
        var skillRecompile = await gate.RecordOutcomeWithReceiptAsync(new DecisionOutcome(
            Domain: "intochat/codebase-guardian",
            ContextText: prompt,
            Action: "approve-clean-ddd-csharp",
            OutcomeScore: 1.0), Ct);
        Assert.True(skillRecompile.TriggeredRecompile);

        var eval = await gate.EvaluateAsync(
            new DecisionStimulus("csharp.review-and-antipattern-gate", prompt, candidates, percept.Vector, percept.Representation),
            Ct);
        Assert.False(eval.Abstained);
        Assert.Equal("approve-clean-ddd-csharp", eval.ChosenAction);
    }

    [Fact]
    public async Task DecisionGate_PureNegativeInhibition_SuppressesInhibitedAction()
    {
        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .AddSingleton<ICapabilityCas, MemoryCapabilityCas>()
            .AddSingleton<ICapabilitySatisfaction>(new AlwaysSatisfiedCapabilities())
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<BrainMindNeuron>();
        os.Register<ResonanceFieldNeuron>();
        os.Register<DecisionGateNeuron>();
        os.Register<EntityPerceptionNeuron>();
        os.Register<DocumentationEntityRouterNeuron>();
        os.Register<InstallationLedgerNeuron>();
        os.Register<InstallationActivationProjection>();
        os.Register<SkillMasteryNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "acct-owner", OwnerBrain));

        var mastery = os.Brain.Get<ISkillMastery>();
        var guardian = CodebaseGuardianSkill.Bundle;
        Assert.True((await mastery.MasterAsync(guardian, guardian.Sha256, Ct)).Succeeded);

        var gate = os.Brain.Get<IDecisionGate>(IDecisionGate.DefaultKey);
        var perception = os.Brain.Get<IEntityPerception>(IEntityPerception.DefaultKey);
        const string prompt = "Review diff: empty catch (Exception) { } swallow hides failure in custom analyzer";
        var percept = await perception.InspectCodeTaskAsync(string.Empty, prompt, Ct);
        string[] candidates =
        [
            "reject-swallow-catch",
            "reject-db0050-or-grain-hazard",
            "reject-aot-reflection-hazard",
            "reject-anemic-or-primitive-obsession",
            "approve-clean-ddd-csharp",
        ];

        // Record ONLY -1.0 negative inhibition for "reject-swallow-catch"
        for (var i = 0; i < 3; i++)
        {
            _ = await gate.RecordOutcomeWithReceiptAsync(new DecisionOutcome(
                Domain: "intochat/codebase-guardian",
                ContextText: prompt,
                Action: "reject-swallow-catch",
                OutcomeScore: -1.0), Ct);
        }

        var eval = await gate.EvaluateAsync(
            new DecisionStimulus("csharp.review-and-antipattern-gate", prompt, candidates, percept.Vector, percept.Representation),
            Ct);
        Assert.True(eval.Abstained || !string.Equals(eval.ChosenAction, "reject-swallow-catch", StringComparison.Ordinal),
            $"Inhibited action 'reject-swallow-catch' must be suppressed, but EvaluateAsync chose '{eval.ChosenAction}' (source={eval.Source}).");
    }

    [Fact]
    public async Task P04_PassiveGreetingScan_SkipsJevEscalation_BatchSkipsSwe_AndRemoteCompassGated()
    {
        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<CountingSystemOneNeuron>();
        os.Register<DecisionGateNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));
        var gate = os.Brain.Get<IDecisionGate>();

        // 1. Default AllowEscalation=false must NOT escalate to Jev on cold/OOD stimulus
        var passive = await gate.EvaluateAsync(
            new DecisionStimulus("swe.architecture-gate", "Hello there!", ["instant-edit", "architect-plan-required"]),
            Ct);
        Assert.True(passive.Abstained);
        Assert.Equal("abstain", passive.Source);

        // 2. EvaluateBatchAsync with includeEngineeringDomains=false skips swe.* heads and does not escalate
        var batch = await gate.EvaluateBatchAsync(
            contextText: "Who are you?",
            includeEngineeringDomains: false,
            allowEscalation: false,
            ct: Ct);
        Assert.Null(batch.BestMatch);
        Assert.Empty(batch.Matches);

        // 3. Zero-token engineering-intent pre-gate
        Assert.False(ResonanceTurnPipeline.HasEngineeringIntent("Hi"));
        Assert.False(ResonanceTurnPipeline.HasEngineeringIntent("Who are you?"));
        Assert.False(ResonanceTurnPipeline.HasEngineeringIntent("Good morning, how are you?"));
        Assert.True(ResonanceTurnPipeline.HasEngineeringIntent("Fix the bug in DecisionGateNeuron.cs"));
        Assert.True(ResonanceTurnPipeline.HasEngineeringIntent("Refactor the Orleans grain for low latency"));

        // 4. Remote compass fallback gated by promotedRuleCount > 0 AND local wave near-miss (>= 0.35f)
        var emptyWave = new ResonanceWaveResult(0, [], [], 0.0, 0.1, 0);
        var emptyDecision = new SystemOneGateDecision(false, null, null, 0f, 0f, 0f, null, [], 0.1, emptyWave, null, null);
        Assert.False(ResonanceTurnPipeline.ShouldFallbackToRemoteCompasses(emptyDecision, promotedRuleCount: 0));
        Assert.False(ResonanceTurnPipeline.ShouldFallbackToRemoteCompasses(emptyDecision, promotedRuleCount: 5));

        var weakWave = new ResonanceWaveResult(1, [("zettel:weak", 0.20f)], [], 0.1, 0.1, 1);
        var weakDecision = new SystemOneGateDecision(false, null, null, 0f, 0f, 0f, null, [], 0.1, weakWave, null, null);
        Assert.False(ResonanceTurnPipeline.ShouldFallbackToRemoteCompasses(weakDecision, promotedRuleCount: 5));

        var nearMissWave = new ResonanceWaveResult(2, [("zettel:near-miss", 0.40f)], [], 0.1, 0.1, 1);
        var nearMissDecision = new SystemOneGateDecision(false, null, null, 0f, 0f, 0f, null, [], 0.1, nearMissWave, null, null);
        Assert.False(ResonanceTurnPipeline.ShouldFallbackToRemoteCompasses(nearMissDecision, promotedRuleCount: 0));
        Assert.True(ResonanceTurnPipeline.ShouldFallbackToRemoteCompasses(nearMissDecision, promotedRuleCount: 3));
    }

    private sealed class AlwaysSatisfiedCapabilities : IntoChat.OS.Modules.Apps.ICapabilitySatisfaction
    {
        public Task<bool> Satisfied(string brain, string capability, CancellationToken ct) => Task.FromResult(true);
    }
}
