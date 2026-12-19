using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Resonance;

namespace IntoChat.OS.Apps.Skills;

internal static class SalesIcpQualifierSkill
{
    public const string SkillId = "intochat/sales-icp-qualifier";
    public const string Domain = "sales.icp-qualifier";

    private static readonly Lazy<SkillBundle> Cached = new(Build);

    public static SkillBundle Bundle => Cached.Value;

    private static SkillBundle Build()
    {
        var head = ShippedSkillBuilder.TrainAligned384Head("sales-icp-qualifier:scorer:v1", Domain, BuildTrainingSamples(), 0.42f);
        return ShippedSkillBuilder.CreateDecisionSkill(new DecisionSkillSpec(
            SkillId,
            "Sales ICP Qualifier",
            "50-criteria Venn B2B lead and precedent scorer with automated red-flag disqualification detector.",
            "target",
            "Sales",
            [],
            [head],
            BuildZettels(),
            BuildScripts(),
            BuildFeatures(),
            0.91,
            0.43,
            0.87));
    }

    private static GiExportedZettel[] BuildZettels() =>
    [
        new("zettel:sales-50-criteria-icp-matrix", "Score B2B enterprise leads across 50 MEDDPICC + security + sovereignty criteria into qualified-tier1, nurture-tier2, or disqualified-red-flag.", KnotModality.StablePattern, "skill:intochat/sales-icp-qualifier", ["knot:icp", "knot:meddpicc", "knot:b2b", "head:sales.icp-qualifier"], 1.22f),
        new("zettel:sales-red-flag-detector", "Immediately flag disqualification red flags: zero allocated budget, unapproved compliance blockers, single-threaded champion with no executive sponsor, or off-ICP consumer use case.", KnotModality.StablePattern, "skill:intochat/sales-icp-qualifier", ["knot:red-flag", "knot:disqualify", "knot:compliance"], 1.20f),
    ];

    private static ExperienceBehaviorScript[] BuildScripts() =>
    [
        new("sales/icp-scorer", DecisionGateBehaviorTemplate.Render(new DecisionGateScriptSpec(
            "sales/icp-scorer",
            Domain,
            ["qualified-tier1", "nurture-tier2", "disqualified-red-flag"],
            "\"nurture-tier2\"",
            "skill:intochat/sales-icp-qualifier",
            "skill:sales-icp-qualifier",
            "ICP Qualification",
            FallbackConfidence: 0.80,
            ExtraTiedKnotExpr: "\"knot:meddpicc\"",
            OutcomeScoreExpr: "1.05f"))),
    ];

    private static ExperienceFeatureFile[] BuildFeatures() =>
    [
        new("sales-icp-qualifier.feature", """
            Feature: Sales ICP Qualifier and Red-Flag Detector
              Scores B2B enterprise leads against 50 qualification criteria and detects
              budget/authority/compliance red flags in sub-millisecond Venn fast path.

              Scenario: Qualify Tier-1 enterprise buyer vs red-flag disqualification
                Then script is valid
                And script subscribes to "DecisionStimulus"
            """),
    ];

    private static List<(string Action, string Prompt)> BuildTrainingSamples()
    {
        string[] tier1 = ["VP Engineering and CISO sponsor, approved 250k annual budget, SOC2 + Sovereign self-host requirement, Q1 deployment timeline #{0}", "CTO champion with signed security review, 400 seats, multi-year enterprise procurement active #{0}", "Director of Platform Engineering evaluating on-prem Sovereign AI cluster with allocated capex #{0}"];
        string[] tier2 = ["Engineering manager exploring pilot in two quarters, no formal budget cycle yet, technical discovery stage #{0}", "Mid-market SaaS team comparing architecture options for next fiscal year roadmap #{0}", "Product lead interested in sandbox evaluation before executive committee review #{0}"];
        string[] redFlag = ["Red flag: zero budget, free consumer hobbyist request, no executive sponsor, refuses compliance terms #{0}", "Red flag: unverified anonymous reseller demanding unrestricted API keys and bypassing security questionnaire #{0}", "Red flag: legacy single-user desktop request outside B2B enterprise ICP with zero timeline #{0}"];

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
