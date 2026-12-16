using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using IntoChat.OS.Modules.AI.Resonance;

namespace IntoChat.OS.Modules.Apps;

/// <summary>Metadata reference and calibration metrics for one compiled decision head exported inside a <see cref="SkillBundle"/>.</summary>
[GenerateSerializer, Alias("apps.compiled-head-blob")]
public sealed record CompiledHeadBlobRef(
    [property: Id(0)] string HeadId,
    [property: Id(1)] string Domain,
    [property: Id(2)] string HeadKind,
    [property: Id(3)] string VectorTagProfile,
    [property: Id(4)] int ReaderRevision,
    [property: Id(5)] string Representation,
    [property: Id(6)] int Dimensions,
    [property: Id(7)] string[] Actions,
    [property: Id(8)] float Temperature,
    [property: Id(9)] float AbstentionThreshold,
    [property: Id(10)] double ReportEce,
    [property: Id(11)] bool IsCalibrated,
    [property: Id(12)] string WeightsCasSha256,
    [property: Id(13)] long WeightsByteLength)
{
    public CompiledHeadBlobRef()
        : this("", "", "", "", 1, "", 0, [], 1.0f, 0.5f, 0d, false, "", 0L) { }
}

/// <summary>Held-out evaluation certificate binding a <see cref="SkillBundle"/> SHA-256 to verified benchmark telemetry and publisher signature.</summary>
[GenerateSerializer, Alias("apps.eval-certificate")]
public sealed record EvalCertificate(
    [property: Id(0)] string BundleSha256,
    [property: Id(1)] int Epoch,
    [property: Id(2)] double HeldOutPassAt1,
    [property: Id(3)] double BaselinePassAt1,
    [property: Id(4)] double OffloadRatio,
    [property: Id(5)] double ExpectedCalibrationError,
    [property: Id(6)] int FoilFalsePositives,
    [property: Id(7)] int BddPassedCount,
    [property: Id(8)] int BddTotalCount,
    [property: Id(9)] DateTimeOffset IssuedAt,
    [property: Id(10)] string SignerPublicKey,
    [property: Id(11)] string SignatureBase64)
{
    public EvalCertificate()
        : this("", 0, 0d, 0d, 0d, 0d, 0, 0, 0, DateTimeOffset.UnixEpoch, "", "") { }
}

/// <summary>Publicly inspectable manifest describing a portable <c>.intochatskill</c> bundle in the Marketplace or Mesh catalog.</summary>
[GenerateSerializer, Alias("apps.skill-manifest")]
public sealed record SkillManifest(
    [property: Id(0)] string SkillId,
    [property: Id(1)] string Publisher,
    [property: Id(2)] string Version,
    [property: Id(3)] string Title,
    [property: Id(4)] string Summary,
    [property: Id(5)] string Icon,
    [property: Id(6)] string Category,
    [property: Id(7)] string[] RequiredEntityContracts,
    [property: Id(8)] int CompiledHeadCount,
    [property: Id(9)] int ZettelCount,
    [property: Id(10)] int RuleCount,
    [property: Id(11)] int ScriptCount,
    [property: Id(12)] int FeatureCount,
    [property: Id(13)] long TotalSizeBytes,
    [property: Id(14)] string Sha256,
    [property: Id(15)] DateTimeOffset PublishedAt,
    [property: Id(16), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? ScreenAppKeys = null,
    [property: Id(17)] int OwnerRuleCount = 0)
{
    public SkillManifest()
        : this("", "", "1.0.0", "", "", "sparkles", "Skill", [], 0, 0, 0, 0, 0, 0L, "", DateTimeOffset.UnixEpoch, null, 0) { }
}

/// <summary>Content-addressed compiled decision head weights payload carried inside a portable <see cref="SkillBundle"/>.</summary>
[GenerateSerializer, Alias("apps.skill-weight-blob")]
public sealed record SkillWeightBlob(
    [property: Id(0)] string CasSha256,
    [property: Id(1)] string BlobBase64)
{
    public SkillWeightBlob() : this("", "") { }
}

/// <summary>
/// Portable, self-contained <c>.intochatskill</c> bundle carrying compiled decision heads, portable Graph B Zettels and counterfactual rules,
/// reactive C# scripts, Gherkin BDD features, optional UI <see cref="SkillManifest.ScreenAppKeys"/> / <see cref="OwnerRules"/>, and an Ed25519-signed <see cref="EvalCertificate"/>.
/// </summary>
[GenerateSerializer, Alias("apps.skill-bundle")]
public sealed record SkillBundle(
    [property: Id(0)] SkillManifest Manifest,
    [property: Id(1)] CompiledHeadBlobRef[] CompiledHeads,
    [property: Id(2)] SkillWeightBlob[] WeightBlobs,
    [property: Id(3)] GiExportedExpertisePack? Expertise,
    [property: Id(4)] ExperienceBehaviorScript[] Scripts,
    [property: Id(5)] ExperienceFeatureFile[] FeatureFiles,
    [property: Id(6)] EvalCertificate EvalCertificate,
    [property: Id(7)] string PublisherSignatureBase64,
    [property: Id(8)] string Sha256,
    [property: Id(9), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ExperienceOwnerRule[]? OwnerRules = null)
{
    public const int MaxBundleBytes = 20 * 1024 * 1024;

    public SkillBundle()
        : this(new SkillManifest(), [], [], null, [], [], new EvalCertificate(), "", "", null) { }

    public static string ComputeDigest(
        SkillManifest manifest,
        CompiledHeadBlobRef[]? compiledHeads,
        SkillWeightBlob[]? weightBlobs,
        GiExportedExpertisePack? expertise,
        ExperienceBehaviorScript[]? scripts,
        ExperienceFeatureFile[]? featureFiles)
        => ComputeDigest(manifest, compiledHeads, weightBlobs, expertise, scripts, featureFiles, ownerRules: null);

    public static string ComputeDigest(
        SkillManifest manifest,
        CompiledHeadBlobRef[]? compiledHeads,
        SkillWeightBlob[]? weightBlobs,
        GiExportedExpertisePack? expertise,
        ExperienceBehaviorScript[]? scripts,
        ExperienceFeatureFile[]? featureFiles,
        ExperienceOwnerRule[]? ownerRules)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var sb = new StringBuilder(512);
        sb.Append("skill-v1|")
            .Append(manifest.SkillId).Append('|')
            .Append(manifest.Publisher).Append('|')
            .Append(manifest.Version).Append('|')
            .Append(manifest.Title).Append('|')
            .Append(manifest.Summary).Append('|')
            .Append(manifest.Icon).Append('|')
            .Append(manifest.Category);

        foreach (var entity in (manifest.RequiredEntityContracts ?? []).OrderBy(static e => e, StringComparer.Ordinal))
        {
            sb.Append("|entity:").Append(entity);
        }

        foreach (var head in (compiledHeads ?? []).OrderBy(static h => h.HeadId, StringComparer.Ordinal))
        {
            sb.Append(CultureInfo.InvariantCulture, $"|head:{head.HeadId}:{head.Domain}:{head.HeadKind}:{head.VectorTagProfile}:{head.ReaderRevision}:{head.Representation}:{head.Dimensions}:")
                .Append(CultureInfo.InvariantCulture, $"{head.Temperature:R}:{head.AbstentionThreshold:R}:{head.ReportEce:R}:{head.IsCalibrated}:{head.WeightsCasSha256}:{head.WeightsByteLength}");
            foreach (var action in head.Actions ?? [])
            {
                sb.Append(":act=").Append(action);
            }
        }

        foreach (var blob in (weightBlobs ?? []).OrderBy(static b => b.CasSha256, StringComparer.Ordinal))
        {
            sb.Append("|blob:").Append(blob.CasSha256).Append(':').Append(blob.BlobBase64);
        }

        if (expertise is not null)
        {
            sb.Append("|expertise:").Append(expertise.SourceTag);
            foreach (var zettel in (expertise.Zettels ?? []).OrderBy(static z => z.KnotId, StringComparer.Ordinal))
            {
                sb.Append(CultureInfo.InvariantCulture, $"|z:{zettel.KnotId}:{zettel.Summary}:{(int)zettel.Modality}:{zettel.EnvironmentAnchor}:{zettel.QualityScore:R}");
                foreach (var tied in (zettel.TiedKnotIds ?? []).OrderBy(static t => t, StringComparer.Ordinal))
                {
                    sb.Append(":tied=").Append(tied);
                }
            }

            foreach (var rule in (expertise.Rules ?? []).OrderBy(static r => r.RuleId, StringComparer.Ordinal))
            {
                sb.Append(CultureInfo.InvariantCulture, $"|r:{rule.RuleId}:{rule.CSharpExpressionSource}:{rule.HierarchyLevel}:{rule.VerificationScore:R}");
                foreach (var binding in (rule.ContextBindings ?? []).OrderBy(static b => b.Key, StringComparer.Ordinal).ThenBy(static b => b.Value, StringComparer.Ordinal))
                {
                    sb.Append(":bind=").Append(binding.Key).Append('=').Append(binding.Value);
                }

                foreach (var anchor in (rule.KnotAnchors ?? []).OrderBy(static a => a, StringComparer.Ordinal))
                {
                    sb.Append(":anchor=").Append(anchor);
                }
            }
        }

        foreach (var script in (scripts ?? []).OrderBy(static s => s.ScriptId, StringComparer.Ordinal))
        {
            sb.Append("|script:").Append(script.ScriptId).Append(':').Append(script.Source);
        }

        foreach (var feature in (featureFiles ?? []).OrderBy(static f => f.Path, StringComparer.Ordinal))
        {
            sb.Append("|feature:").Append(feature.Path).Append(':').Append(feature.Content);
        }

        if (manifest.ScreenAppKeys is { Length: > 0 } screenAppKeys)
        {
            foreach (var screenKey in screenAppKeys.OrderBy(static k => k, StringComparer.Ordinal))
            {
                sb.Append("|screen:").Append(screenKey);
            }
        }

        if (ownerRules is { Length: > 0 })
        {
            foreach (var ownerRule in ownerRules
                .OrderBy(static r => r.Subject, StringComparer.Ordinal)
                .ThenBy(static r => r.RuleText, StringComparer.Ordinal))
            {
                sb.Append("|rule:").Append(ownerRule.Subject).Append(':').Append(ownerRule.RuleText).Append(':').Append(ownerRule.Importance);
            }
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }
}

/// <summary>Self-contained cross-brain-safe skill share payload embedded in DM/Mesh sharing cards.</summary>
[GenerateSerializer, Alias("apps.skill-share-payload")]
public sealed record SkillSharePayload(
    [property: Id(0)] string SkillId,
    [property: Id(1)] string Publisher,
    [property: Id(2)] string Title,
    [property: Id(3)] string Summary,
    [property: Id(4)] string Version,
    [property: Id(5)] string Icon,
    [property: Id(6)] int CompiledHeadCount,
    [property: Id(7)] int ZettelCount,
    [property: Id(8)] int RuleCount,
    [property: Id(9)] double HeldOutPassAt1,
    [property: Id(10)] string[] RequiredEntityContracts,
    [property: Id(11)] string Sha256)
{
    public SkillSharePayload() : this("", "", "", "", "1.0.0", "sparkles", 0, 0, 0, 0d, [], "") { }
}

/// <summary>Outcome of privacy, PII/secret, PE metadata, size limit, and BDD safety scanning for a <see cref="SkillBundle"/>.</summary>
[GenerateSerializer, Alias("apps.skill-safety-scan")]
public sealed record SkillSafetyScanReport(
    [property: Id(0)] bool Passed,
    [property: Id(1)] string[] Findings,
    [property: Id(2)] long InspectedBytes,
    [property: Id(3)] string BundleSha256)
{
    public SkillSafetyScanReport() : this(false, [], 0L, "") { }
}

/// <summary>Result of packaging and verifying a brain skill into an exportable <see cref="SkillBundle"/>.</summary>
[GenerateSerializer, Alias("apps.skill-pack-result")]
public sealed record SkillPackResult(
    [property: Id(0)] bool Succeeded,
    [property: Id(1)] SkillBundle? Bundle,
    [property: Id(2)] SkillSafetyScanReport SafetyScan,
    [property: Id(3)] string? CasHash = null,
    [property: Id(4)] string? Error = null)
{
    public SkillPackResult() : this(false, null, new SkillSafetyScanReport(), null, null) { }
}

/// <summary>Result of zero-shot mastering (signature check, entity binding, compass alignment, BDD dry-run, overlay activation) of a <see cref="SkillBundle"/> on a brain.</summary>
[GenerateSerializer, Alias("apps.skill-mastery-report")]
public sealed record SkillMasteryReport(
    [property: Id(0)] bool Succeeded,
    [property: Id(1)] string SkillId,
    [property: Id(2)] bool SignatureVerified,
    [property: Id(3)] bool EntitiesBound,
    [property: Id(4)] bool BddVerified,
    [property: Id(5)] string[] BoundEntities,
    [property: Id(6)] string[] MissingEntities,
    [property: Id(7)] int ActivatedHeads,
    [property: Id(8)] int ActivatedZettels,
    [property: Id(9)] int ActivatedRules,
    [property: Id(10)] string? OverlayAnchor = null,
    [property: Id(11)] string? Error = null)
{
    public SkillMasteryReport() : this(false, "", false, false, false, [], [], 0, 0, 0, null, null) { }
}

/// <summary>DI registration for a first-party shipped <see cref="SkillBundle"/> mini-graph seeded into the Marketplace.</summary>
public sealed record ShippedSkillRegistration(SkillBundle Bundle);

/// <summary>Packages, safety-scans, and verifies portable <c>.intochatskill</c> bundles from a brain's live expertise and compiled heads.</summary>
[NeuronAlias("apps.skill-packager"), DefaultNeuronType("apps.skill-packager"), DefaultNeuronKey(DefaultKey)]
public interface ISkillPackager
{
    const string DefaultKey = "main";

    Task<SkillPackResult> PackAsync(
        string skillId,
        string version = "1.0.0",
        string? outputPath = null,
        CancellationToken ct = default);

    [ReadOnlyCall]
    Task<SkillSafetyScanReport> VerifyAsync(
        SkillBundle bundle,
        CancellationToken ct = default);
}

/// <summary>Installs and inhibits portable <see cref="SkillBundle"/> overlays onto a brain without modifying base weights.</summary>
[NeuronAlias("apps.skill-mastery"), DefaultNeuronType("apps.skill-mastery"), DefaultNeuronKey(DefaultKey)]
public interface ISkillMastery
{
    const string DefaultKey = "main";

    [PersonOnly("Installing a skill overlay requires a signed-in person.")]
    Task<SkillMasteryReport> MasterAsync(
        SkillBundle bundle,
        string approvedSha256,
        CancellationToken ct = default);

    [PersonOnly("Inhibiting an installed skill overlay requires a signed-in person.")]
    Task<bool> InhibitAsync(
        string skillId,
        CancellationToken ct = default);
}
