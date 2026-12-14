using DigitalBrain;
using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Domain;

namespace IntoChat.OS.Tests.Unit.Resonance;

/// <summary>
/// Pure zero-mock DDD unit tests for <see cref="CounterfactualSkillInducer"/>, <see cref="GenerativeSkillPlanMatcher"/>,
/// <see cref="DeclarativeGenerativeNode"/>, and Level-(N+1) <see cref="CompositeGenerativeNode"/> fractal composition (<c>doc2 §4</c>).
/// </summary>
public sealed class GenerativeNodeAndSkillInductionFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Induces3StepDataflowSkill_VerifiesAgainstFoils_AndEvaluatesUnseenInputInMicroseconds()
    {
        var ep1 = BuildEpisode(
            "ep-1",
            "Triage and ship hotfix for module auth",
            "Shipped ino/auth-1 (sha-A) on wt-auth-1.",
            ("prepare_worktree", """{"goal":"auth"}""", """{"worktreeId":"wt-auth-1","baseSha":"sha-A","branchName":"ino/auth-1"}"""),
            ("write_file", """{"relativePath":"HOTFIX.txt","content":"sha-A","worktreeId":"wt-auth-1"}""", """{"ok":true}"""),
            ("commit_worktree", """{"worktreeId":"wt-auth-1","commitMessage":"ino/auth-1"}""", """{"pushed":true}"""));

        var ep2 = BuildEpisode(
            "ep-2",
            "Triage and ship hotfix for module billing",
            "Shipped ino/billing-1 (sha-B) on wt-billing-1.",
            ("prepare_worktree", """{"goal":"billing"}""", """{"worktreeId":"wt-billing-1","baseSha":"sha-B","branchName":"ino/billing-1"}"""),
            ("write_file", """{"relativePath":"HOTFIX.txt","content":"sha-B","worktreeId":"wt-billing-1"}""", """{"ok":true}"""),
            ("commit_worktree", """{"worktreeId":"wt-billing-1","commitMessage":"ino/billing-1"}""", """{"pushed":true}"""));

        var foil = BuildEpisode("foil-1", "What time is daily standup?", "09:30 UTC.");

        var cluster = new[] { ep1, ep2 };
        var sig = CounterfactualSkillInducer.ComputeClusterSignature(cluster);
        var rule = CounterfactualSkillInducer.SynthesizeRule(cluster, sig, [foil]);
        Assert.NotNull(rule);

        var evaluator = new SandboxedRuleExpressionEvaluator();
        var verification = await CounterfactualSkillInducer.VerifyCandidateCounterfactuallyAsync(
            evaluator, rule!, [foil], cluster, requirePositiveMatches: true, Ct);
        Assert.True(verification.Passed);

        var node = new DeclarativeGenerativeNode(rule! with { VerificationScore = verification.Score });
        var eval = await node.EvaluateAsync(new ResonanceEvaluationContext(
            BrainId: "owner",
            Utterance: "Please triage and ship hotfix for module resonance",
            Seed: 2,
            TimestampUnixMs: 1_000,
            Modality: NodeModality.Text,
            EnvironmentAnchor: "conversations/main",
            Bindings: rule.ContextBindings,
            ActiveFrontier: new Dictionary<string, float>()), Ct);

        Assert.False(eval.Abstained);
        Assert.Equal(3, eval.PlannedCalls.Count);
        Assert.Equal("""{"goal":"resonance"}""", eval.PlannedCalls[0].ArgumentsJson);
        Assert.Contains("{STEP_0_$.worktreeId}", eval.PlannedCalls[1].ArgumentsJson, StringComparison.Ordinal);
        Assert.Contains("{STEP_0_$.baseSha}", eval.PlannedCalls[1].ArgumentsJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CompositeGenerativeNode_ComposesLevel1ChildNodesIntoLevel2Workflow_AndAbstainsWhenAnyChildAbstains()
    {
        var epA1 = BuildEpisode("a1", "Audit C# file src/AppHost.cs", "Outlined.", ("roslyn_outline", """{"relativePath":"src/AppHost.cs"}""", "{}"));
        var epA2 = BuildEpisode("a2", "Audit C# file src/Kernel.cs", "Outlined.", ("roslyn_outline", """{"relativePath":"src/Kernel.cs"}""", "{}"));
        var epB1 = BuildEpisode("b1", "Audit C# file src/AppHost.cs", "Checked.", ("roslyn_diagnostics", """{"relativePath":"src/AppHost.cs"}""", "{}"));
        var epB2 = BuildEpisode("b2", "Audit C# file src/Kernel.cs", "Checked.", ("roslyn_diagnostics", """{"relativePath":"src/Kernel.cs"}""", "{}"));

        var ruleOutline = CounterfactualSkillInducer.SynthesizeRule([epA1, epA2], "outline", [])! with { VerificationScore = 1.0f };
        var ruleDiag = CounterfactualSkillInducer.SynthesizeRule([epB1, epB2], "diag", [])! with { VerificationScore = 1.0f };

        var child1 = new DeclarativeGenerativeNode(ruleOutline);
        var child2 = new DeclarativeGenerativeNode(ruleDiag);
        var compositeDescriptor = new RuleExpression("rule:L2:csharp-full-audit", "// composite", 2, ruleOutline.ContextBindings, 0.98f, HierarchyLevel: 2, VerificationScore: 1.0f);
        var composite = new CompositeGenerativeNode("rule:L2:csharp-full-audit", level: 2, [child1, child2], compositeDescriptor);

        var hit = await composite.EvaluateAsync(new ResonanceEvaluationContext(
            "owner",
            "Audit C# file src/Settings.cs",
            Seed: 1,
            TimestampUnixMs: 2_000,
            Modality: NodeModality.Text,
            EnvironmentAnchor: "conversations/main",
            Bindings: ruleOutline.ContextBindings,
            ActiveFrontier: new Dictionary<string, float>()), Ct);

        Assert.False(hit.Abstained);
        Assert.Equal(2, hit.PlannedCalls.Count);
        Assert.Equal("roslyn_outline", hit.PlannedCalls[0].ToolName);
        Assert.Equal("roslyn_diagnostics", hit.PlannedCalls[1].ToolName);
        Assert.Contains("src/Settings.cs", hit.PlannedCalls[0].ArgumentsJson, StringComparison.Ordinal);
        Assert.Contains("src/Settings.cs", hit.PlannedCalls[1].ArgumentsJson, StringComparison.Ordinal);

        var miss = await composite.EvaluateAsync(new ResonanceEvaluationContext(
            "owner",
            "What is the weather in Tokyo?",
            Seed: 1,
            TimestampUnixMs: 2_001,
            Modality: NodeModality.Text,
            EnvironmentAnchor: "conversations/main",
            Bindings: ruleOutline.ContextBindings,
            ActiveFrontier: new Dictionary<string, float>()), Ct);

        Assert.True(miss.Abstained);
    }

    private static CognitiveEpisodeTrace BuildEpisode(
        string id,
        string utterance,
        string reply,
        params (string Tool, string Args, string Result)[] calls)
        => new(
            id,
            utterance,
            reply,
            calls,
            ConceptTokenizer.ExtractConceptAndToolNodeIds(utterance, calls),
            HybridMemoryEmbedder.LocalDeterministicEmbed(utterance),
            TimestampUnixMs: 1_000);
}
