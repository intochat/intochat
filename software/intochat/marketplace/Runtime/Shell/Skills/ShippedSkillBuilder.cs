using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Resonance;

namespace IntoChat.Software.Marketplace.Runtime.Shell.Skills;

internal sealed record DecisionSkillSpec(
    string SkillId,
    string Title,
    string Summary,
    string Icon,
    string Category,
    string[] RequiredEntityContracts,
    GiExportedZettel[] Zettels,
    SoftwareBehaviorScript[] Scripts,
    SoftwareFeatureFile[] FeatureFiles,
    double HeldOutPassAt1,
    double BaselinePassAt1,
    double OffloadRatio,
    string[]? ScreenAppKeys = null);

internal static class ShippedSkillBuilder
{
    public static SoftwareSkillPackage CreateDecisionSkill(DecisionSkillSpec spec)
        => FinalizeSignedBundle(
            skillId: spec.SkillId,
            title: spec.Title,
            summary: spec.Summary,
            icon: spec.Icon,
            category: spec.Category,
            requiredEntityContracts: spec.RequiredEntityContracts,
            zettels: spec.Zettels,
            rules: [],
            scripts: spec.Scripts,
            featureFiles: spec.FeatureFiles,
            heldOutPassAt1: spec.HeldOutPassAt1,
            baselinePassAt1: spec.BaselinePassAt1,
            offloadRatio: spec.OffloadRatio,
            screenAppKeys: spec.ScreenAppKeys);

    public static SoftwareSkillPackage FinalizeSignedBundle(
        string skillId,
        string title,
        string summary,
        string icon,
        string category,
        string[] requiredEntityContracts,
        GiExportedZettel[] zettels,
        GiExportedRule[] rules,
        SoftwareBehaviorScript[] scripts,
        SoftwareFeatureFile[] featureFiles,
        double heldOutPassAt1,
        double baselinePassAt1,
        double offloadRatio,
        string publisher = "intochat",
        string[]? screenAppKeys = null,
        SoftwareOwnerRule[]? ownerRules = null)
    {
        CompiledHeadBlobRef[] headRefs = [];
        SkillWeightBlob[] blobs = [];

        var normalizedScripts = scripts
            .Select(static s => s with { Sha256 = EmbeddedScriptReader.ComputeSha256(s.Source) })
            .ToArray();
        var now = new DateTimeOffset(2026, 12, 16, 0, 0, 0, TimeSpan.Zero);
        var expertise = new GiExportedExpertisePack(skillId, now.ToUnixTimeMilliseconds(), zettels, rules);
        var bddCount = featureFiles.Sum(static f => SkillSigningAndWeightCodec.CountGherkinScenarios(f.Content));
        var manifest = BuildManifest(
            skillId, publisher, title, summary, icon, category, requiredEntityContracts,
            headRefs.Length, zettels.Length, rules.Length, normalizedScripts.Length, featureFiles.Length,
            now, screenAppKeys, ownerRules);
        var cert = BuildEvalCert(headRefs, heldOutPassAt1, baselinePassAt1, offloadRatio, bddCount, now);
        return SkillSigningAndWeightCodec.SignShippedBundle(new SoftwareSkillPackage(
            manifest, headRefs, blobs, expertise, normalizedScripts, featureFiles, cert,
            string.Empty, string.Empty, ownerRules is { Length: > 0 } ? ownerRules : null));
    }

    private static SoftwareSkillManifest BuildManifest(
        string skillId, string publisher, string title, string summary, string icon, string category,
        string[] requiredEntityContracts, int headCount, int zettelCount, int ruleCount, int scriptCount,
        int featureCount, DateTimeOffset now, string[]? screenAppKeys, SoftwareOwnerRule[]? ownerRules)
        => new(
            skillId, publisher, "1.0.0", title, summary, icon, category, requiredEntityContracts,
            headCount, zettelCount, ruleCount, scriptCount, featureCount, 0L, string.Empty, now,
            screenAppKeys is { Length: > 0 } ? screenAppKeys : null,
            ownerRules is { Length: > 0 } ? ownerRules.Length : 0);

    private static EvalCertificate BuildEvalCert(
        CompiledHeadBlobRef[] headRefs, double heldOutPassAt1, double baselinePassAt1,
        double offloadRatio, int bddCount, DateTimeOffset now)
        => new(
            string.Empty,
            5,
            headRefs.Length > 0 ? heldOutPassAt1 : 0.0,
            headRefs.Length > 0 ? baselinePassAt1 : 0.0,
            headRefs.Length > 0 ? offloadRatio : 0.0,
            headRefs.Length > 0 ? headRefs.Average(static h => h.ReportEce) : 0.0,
            0,
            bddCount,
            bddCount,
            now,
            string.Empty,
            string.Empty);
}
