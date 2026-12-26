using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Resonance;

namespace IntoChat.Software.Marketplace.Runtime.Shell.Skills;

internal static class SalesIcpQualifierSkill
{
    public const string SkillId = "intochat/sales-icp-qualifier";
    public const string Domain = "sales.icp-qualifier";

    private static readonly Lazy<SoftwareSkillPackage> Cached = new(Build);

    public static SoftwareSkillPackage Bundle => Cached.Value;

    private static SoftwareSkillPackage Build()
    {
        return ShippedSkillBuilder.CreateDecisionSkill(new DecisionSkillSpec(
            SkillId,
            "Sales ICP Qualifier",
            "50-criteria Venn B2B lead and precedent scorer with automated red-flag disqualification detector.",
            "target",
            "Sales",
            [],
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

    private static SoftwareBehaviorScript[] BuildScripts() =>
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

    private static SoftwareFeatureFile[] BuildFeatures() =>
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
}
