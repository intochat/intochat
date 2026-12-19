using DigitalBrain.Decisions;
using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Resonance;

namespace IntoChat.OS.Apps.Skills;

internal sealed record DecisionSkillSpec(
    string SkillId,
    string Title,
    string Summary,
    string Icon,
    string Category,
    string[] RequiredEntityContracts,
    IReadOnlyList<CompiledDecisionHead> Heads,
    GiExportedZettel[] Zettels,
    ExperienceBehaviorScript[] Scripts,
    ExperienceFeatureFile[] FeatureFiles,
    double HeldOutPassAt1,
    double BaselinePassAt1,
    double OffloadRatio,
    string[]? ScreenAppKeys = null);

internal static class ShippedSkillBuilder
{
    public static SkillBundle CreateDecisionSkill(DecisionSkillSpec spec)
        => FinalizeSignedBundle(
            skillId: spec.SkillId,
            title: spec.Title,
            summary: spec.Summary,
            icon: spec.Icon,
            category: spec.Category,
            requiredEntityContracts: spec.RequiredEntityContracts,
            heads: spec.Heads,
            zettels: spec.Zettels,
            rules: [],
            scripts: spec.Scripts,
            featureFiles: spec.FeatureFiles,
            heldOutPassAt1: spec.HeldOutPassAt1,
            baselinePassAt1: spec.BaselinePassAt1,
            offloadRatio: spec.OffloadRatio,
            screenAppKeys: spec.ScreenAppKeys);

    public static CompiledDecisionHead TrainCodeStackHead(
        string headId,
        string domain,
        IReadOnlyList<(string Action, string Prompt)> samples,
        float abstentionThreshold = 0.45f)
    {
        var tag = new VectorTag(
            Encoder: SkillVectorEncoders.CodeStackRepresentation,
            ReaderRevision: 1,
            Representation: SkillVectorEncoders.CodeStackRepresentation,
            Dimensions: SkillVectorEncoders.CodeStackDimensions,
            Fields: ["context"]);

        var cases = samples.Select(static s => new DecisionTrainingCase(s.Action, SkillVectorEncoders.BuildCodeStack768(s.Prompt), 1.0, tag)).ToArray();
        return VennHeadCompiler.Compile(headId, domain, HeadKind.Rank16BilinearAwr, tag, cases, abstentionThreshold: abstentionThreshold, maxEpochs: 90);
    }

    public static CompiledDecisionHead TrainAligned384Head(
        string headId,
        string domain,
        IReadOnlyList<(string Action, string Prompt)> samples,
        float abstentionThreshold = 0.45f)
    {
        var tag = new VectorTag(
            Encoder: "deterministic-384",
            ReaderRevision: 1,
            Representation: SkillVectorEncoders.Aligned384Representation,
            Dimensions: SkillVectorEncoders.Aligned384Dimensions,
            Fields: ["context"]);

        var cases = samples.Select(static s => new DecisionTrainingCase(s.Action, SkillVectorEncoders.BuildAligned384(s.Prompt), 1.0, tag)).ToArray();
        return VennHeadCompiler.Compile(headId, domain, HeadKind.Rank16BilinearAwr, tag, cases, abstentionThreshold: abstentionThreshold, maxEpochs: 90);
    }

    public static CompiledDecisionHead TrainImageSpectral64Head(
        string headId,
        string domain,
        IReadOnlyList<(string Action, byte R, byte G, byte B, byte A, byte CenterR, byte CenterG, byte CenterB, bool NoisyBorder)> samples,
        float abstentionThreshold = 0.45f)
    {
        var tag = new VectorTag(
            Encoder: SkillVectorEncoders.ImageSpectralRepresentation,
            ReaderRevision: 1,
            Representation: SkillVectorEncoders.ImageSpectralRepresentation,
            Dimensions: SkillVectorEncoders.ImageSpectralDimensions,
            Fields: ["border", "laplacian"]);

        var cases = samples.Select(static (s, i) => new DecisionTrainingCase(
            s.Action,
            SkillVectorEncoders.BuildImageSpectral64(s.R, s.G, s.B, s.A, s.CenterR, s.CenterG, s.CenterB, s.NoisyBorder, i),
            1.0,
            tag)).ToArray();
        return VennHeadCompiler.Compile(headId, domain, HeadKind.Rank16BilinearAwr, tag, cases, abstentionThreshold: abstentionThreshold, maxEpochs: 90);
    }

    public static SkillBundle FinalizeSignedBundle(
        string skillId,
        string title,
        string summary,
        string icon,
        string category,
        string[] requiredEntityContracts,
        IReadOnlyList<CompiledDecisionHead> heads,
        GiExportedZettel[] zettels,
        GiExportedRule[] rules,
        ExperienceBehaviorScript[] scripts,
        ExperienceFeatureFile[] featureFiles,
        double heldOutPassAt1,
        double baselinePassAt1,
        double offloadRatio,
        string publisher = "intochat",
        string[]? screenAppKeys = null,
        ExperienceOwnerRule[]? ownerRules = null)
    {
        var headRefs = new CompiledHeadBlobRef[heads.Count];
        var blobs = new SkillWeightBlob[heads.Count];
        for (var i = 0; i < heads.Count; i++)
        {
            (headRefs[i], blobs[i]) = SkillSigningAndWeightCodec.SerializeHead(heads[i]);
        }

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
        return SkillSigningAndWeightCodec.SignShippedBundle(new SkillBundle(
            manifest, headRefs, blobs, expertise, normalizedScripts, featureFiles, cert,
            string.Empty, string.Empty, ownerRules is { Length: > 0 } ? ownerRules : null));
    }

    private static SkillManifest BuildManifest(
        string skillId, string publisher, string title, string summary, string icon, string category,
        string[] requiredEntityContracts, int headCount, int zettelCount, int ruleCount, int scriptCount,
        int featureCount, DateTimeOffset now, string[]? screenAppKeys, ExperienceOwnerRule[]? ownerRules)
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
