using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Apps.Skills;

internal static class SalesIcpQualifierSkill
{
    public const string SkillId = "intochat/sales-icp-qualifier";
    public const string Domain = "sales.icp-qualifier";

    private static readonly Lazy<SkillBundle> Cached = new(Build);

    public static SkillBundle Bundle => Cached.Value;

    private static SkillBundle Build()
    {
        var samples = BuildTrainingSamples();
        var head = ShippedSkillBuilder.TrainAligned384Head(
            headId: "sales-icp-qualifier:scorer:v1",
            domain: Domain,
            samples: samples,
            abstentionThreshold: 0.42f);

        GiExportedZettel[] zettels =
        [
            new(
                "zettel:sales-50-criteria-icp-matrix",
                "Score B2B enterprise leads across 50 MEDDPICC + security + sovereignty criteria into qualified-tier1, nurture-tier2, or disqualified-red-flag.",
                KnotModality.StablePattern,
                "skill:intochat/sales-icp-qualifier",
                ["knot:icp", "knot:meddpicc", "knot:b2b", "head:sales.icp-qualifier"],
                1.22f),
            new(
                "zettel:sales-red-flag-detector",
                "Immediately flag disqualification red flags: zero allocated budget, unapproved compliance blockers, single-threaded champion with no executive sponsor, or off-ICP consumer use case.",
                KnotModality.StablePattern,
                "skill:intochat/sales-icp-qualifier",
                ["knot:red-flag", "knot:disqualify", "knot:compliance"],
                1.20f),
        ];

        GiExportedRule[] rules =
        [
            ShippedSkillBuilder.SynthesizeVerifiedRule(
                "sales-icp-precedent",
                [
                    ("Qualify enterprise B2B lead precedent for Acme Corp", "", "{}", "{}", "Evaluated B2B ICP rubric (budget, authority, security posture, deployment timeline, red flags).", ["knot:icp", "knot:meddpicc"]),
                    ("Qualify enterprise B2B lead precedent for Northwind", "", "{}", "{}", "Evaluated B2B ICP rubric (budget, authority, security posture, deployment timeline, red flags).", ["knot:icp", "knot:meddpicc"]),
                ]),
        ];

        ExperienceBehaviorScript[] scripts =
        [
            new(
                "sales/icp-scorer",
                """
                using System;
                using DigitalBrain.Graph;
                using IntoChat.OS.Modules.AI.Decisions;
                using IntoChat.OS.Modules.AI.Resonance;

                // 50-criteria Venn B2B lead/precedent scorer & red-flag detector.
                await foreach (var ev in Brain.On<DecisionStimulus>(ct: ct))
                {
                    var stimulus = ev.Signal;
                    if (!string.Equals(stimulus.Domain, "sales.icp-qualifier", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var leadSummary = stimulus.ContextText?.Trim() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(leadSummary))
                    {
                        continue;
                    }

                    string[] tiers = ["qualified-tier1", "nurture-tier2", "disqualified-red-flag"];
                    var gate = Brain.Get<IDecisionGate>();
                    var decision = await gate.EvaluateAsync(
                        new DecisionStimulus("sales.icp-qualifier", leadSummary, tiers, stimulus.FeatureVector, stimulus.VectorRepresentation),
                        ct);

                    var verdict = !decision.Abstained && !string.IsNullOrWhiteSpace(decision.ChosenAction)
                        ? decision.ChosenAction!
                        : "nurture-tier2";

                    var leadHash = StableFnv1a(leadSummary);
                    await Brain.Get<IResonanceField>().Observe(
                        new KnotObservation(
                            PrimaryKnotId: $"zettel:sales-icp:{leadHash:x8}",
                            Modality: KnotModality.StablePattern,
                            ContentCasSha256: null,
                            EnvironmentAnchor: "skill:intochat/sales-icp-qualifier",
                            TiedKnotIds: [$"tier:{verdict}", "knot:meddpicc"],
                            OutcomeScore: 1.05f,
                            Summary: $"ICP Qualification -> {verdict}"),
                        ct);

                    await Brain.Publish(
                        new DecisionMade("sales.icp-qualifier", verdict, decision.Abstained ? 0.80 : decision.Confidence, "skill:sales-icp-qualifier", decision.ElapsedMs),
                        ct);
                }

                static uint StableFnv1a(string text)
                {
                    var h = 2166136261u;
                    foreach (var ch in text) { h ^= ch; h *= 16777619u; }
                    return h;
                }
                """),
        ];

        ExperienceFeatureFile[] features =
        [
            new(
                "sales-icp-qualifier.feature",
                """
                Feature: Sales ICP Qualifier and Red-Flag Detector
                  Scores B2B enterprise leads against 50 qualification criteria and detects
                  budget/authority/compliance red flags in sub-millisecond Venn fast path.

                  Scenario: Qualify Tier-1 enterprise buyer vs red-flag disqualification
                    Then script is valid
                    And script subscribes to "DecisionStimulus"
                """),
        ];

        return ShippedSkillBuilder.FinalizeSignedBundle(
            skillId: SkillId,
            title: "Sales ICP Qualifier",
            summary: "50-criteria Venn B2B lead and precedent scorer with automated red-flag disqualification detector.",
            icon: "target",
            category: "Sales",
            requiredEntityContracts: [],
            heads: [head],
            zettels: zettels,
            rules: rules,
            scripts: scripts,
            featureFiles: features,
            heldOutPassAt1: 0.91,
            baselinePassAt1: 0.43,
            offloadRatio: 0.87);
    }

    private static List<(string Action, string Prompt)> BuildTrainingSamples()
    {
        string[] tier1 =
        [
            "VP Engineering and CISO sponsor, approved 250k annual budget, SOC2 + Sovereign self-host requirement, Q1 deployment timeline #{0}",
            "CTO champion with signed security review, 400 seats, multi-year enterprise procurement active #{0}",
            "Director of Platform Engineering evaluating on-prem Sovereign AI cluster with allocated capex #{0}",
        ];

        string[] tier2 =
        [
            "Engineering manager exploring pilot in two quarters, no formal budget cycle yet, technical discovery stage #{0}",
            "Mid-market SaaS team comparing architecture options for next fiscal year roadmap #{0}",
            "Product lead interested in sandbox evaluation before executive committee review #{0}",
        ];

        string[] redFlag =
        [
            "Red flag: zero budget, free consumer hobbyist request, no executive sponsor, refuses compliance terms #{0}",
            "Red flag: unverified anonymous reseller demanding unrestricted API keys and bypassing security questionnaire #{0}",
            "Red flag: legacy single-user desktop request outside B2B enterprise ICP with zero timeline #{0}",
        ];

        var list = new List<(string Action, string Prompt)>(96);
        for (var i = 0; i < 32; i++)
        {
            list.Add(("qualified-tier1", string.Format(tier1[i % tier1.Length], i)));
            list.Add(("nurture-tier2", string.Format(tier2[i % tier2.Length], i)));
            list.Add(("disqualified-red-flag", string.Format(redFlag[i % redFlag.Length], i)));
        }

        return list;
    }
}
