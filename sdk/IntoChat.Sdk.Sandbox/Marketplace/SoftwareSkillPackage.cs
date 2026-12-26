using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Packages;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Resonance;

namespace IntoChat.Sdk.Sandbox.Marketplace;

[GenerateSerializer, Alias("apps.experience-behavior-script")]
public sealed record SoftwareBehaviorScript(
    [property: Id(0)] string ScriptId,
    [property: Id(1)] string Source,
    [property: Id(2)] string? Sha256 = null);

[GenerateSerializer, Alias("apps.experience-feature-file")]
public sealed record SoftwareFeatureFile(
    [property: Id(0)] string Path,
    [property: Id(1)] string Content);

[GenerateSerializer, Alias("apps.experience-owner-rule")]
public sealed record SoftwareOwnerRule(
    [property: Id(0)] string Subject,
    [property: Id(1)] string RuleText,
    [property: Id(2)] int Importance = 9);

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
    public CompiledHeadBlobRef() : this("", "", "", "", 1, "", 0, [], 1.0f, 0.5f, 0d, false, "", 0L) { }
}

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
    public EvalCertificate() : this("", 0, 0d, 0d, 0d, 0d, 0, 0, 0, DateTimeOffset.UnixEpoch, "", "") { }
}

[GenerateSerializer, Alias("apps.skill-manifest")]
public sealed record SoftwareSkillManifest(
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
    public SoftwareSkillManifest() : this("", "", "1.0.0", "", "", "sparkles", "Skill", [], 0, 0, 0, 0, 0, 0L, "", DateTimeOffset.UnixEpoch, null, 0) { }
}

[GenerateSerializer, Alias("apps.skill-weight-blob")]
public sealed record SkillWeightBlob([property: Id(0)] string CasSha256, [property: Id(1)] string BlobBase64)
{
    public SkillWeightBlob() : this("", "") { }
}

[GenerateSerializer, Alias("apps.skill-bundle")]
public sealed record SoftwareSkillPackage(
    [property: Id(0)] SoftwareSkillManifest Manifest,
    [property: Id(1)] CompiledHeadBlobRef[] CompiledHeads,
    [property: Id(2)] SkillWeightBlob[] WeightBlobs,
    [property: Id(3)] GiExportedExpertisePack? Expertise,
    [property: Id(4)] SoftwareBehaviorScript[] Scripts,
    [property: Id(5)] SoftwareFeatureFile[] FeatureFiles,
    [property: Id(6)] EvalCertificate EvalCertificate,
    [property: Id(7)] string PublisherSignatureBase64,
    [property: Id(8)] string Sha256,
    [property: Id(9), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SoftwareOwnerRule[]? OwnerRules = null)
{
    public const int MaxBundleBytes = 20 * 1024 * 1024;

    public SoftwareSkillPackage() : this(new SoftwareSkillManifest(), [], [], null, [], [], new EvalCertificate(), "", "", null) { }

    [Id(10), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PortableKnowledgeGraph? PortableGraph { get; init; }

    public string ComputeSha256()
        => ComputeDigest(Manifest, CompiledHeads, WeightBlobs, Expertise, Scripts, FeatureFiles, OwnerRules);

    public static SoftwareSkillPackage FromExportedExpertise(
        GiExportedExpertisePack pack,
        string publisher,
        string slug = "senior-expertise",
        string version = "1.0.0",
        string? title = null,
        string? summary = null,
        string icon = "sparkles",
        string category = "Engineering",
        SoftwareBehaviorScript[]? scripts = null,
        SoftwareFeatureFile[]? featureFiles = null,
        SoftwareOwnerRule[]? ownerRules = null,
        string[]? screenAppKeys = null,
        string[]? requiredContracts = null,
        TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(pack);
        ArgumentException.ThrowIfNullOrWhiteSpace(publisher);
        var cleanPublisher = publisher.Trim().ToLowerInvariant();
        var cleanSlug = string.IsNullOrWhiteSpace(slug) ? "senior-expertise" : slug.Trim().ToLowerInvariant();
        if (cleanSlug.Contains('/', StringComparison.Ordinal)) { cleanSlug = cleanSlug[(cleanSlug.LastIndexOf('/') + 1)..]; }
        var normalizedId = $"{cleanPublisher}/{cleanSlug}";
        var cleanScripts = (scripts ?? []).Select(static s => s with
        {
            Sha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(s.Source ?? string.Empty))),
        }).ToArray();
        var cleanFeatures = featureFiles ?? [];
        var cleanRules = ownerRules;
        var taggedPack = pack with { SourceTag = normalizedId };
        var now = (clock ?? TimeProvider.System).GetUtcNow();
        var draftManifest = new SoftwareSkillManifest(
            normalizedId,
            cleanPublisher,
            string.IsNullOrWhiteSpace(version) ? "1.0.0" : version.Trim(),
            string.IsNullOrWhiteSpace(title) ? $"Senior Expertise ({cleanSlug})" : title.Trim(),
            string.IsNullOrWhiteSpace(summary) ? $"Portable Knot-GI expertise pack ({pack.Zettels.Length} Zettel-Knots, {pack.Rules.Length} verified rules)." : summary.Trim(),
            icon,
            category,
            requiredContracts ?? [],
            CompiledHeadCount: 0,
            ZettelCount: taggedPack.Zettels.Length,
            RuleCount: taggedPack.Rules.Length,
            ScriptCount: cleanScripts.Length,
            FeatureCount: cleanFeatures.Length,
            TotalSizeBytes: 0L,
            Sha256: string.Empty,
            PublishedAt: now,
            ScreenAppKeys: screenAppKeys is { Length: > 0 } ? screenAppKeys : null,
            OwnerRuleCount: cleanRules?.Length ?? 0);
        var digest = ComputeDigest(draftManifest, [], [], taggedPack, cleanScripts, cleanFeatures, cleanRules);
        return new SoftwareSkillPackage(
            draftManifest with { Sha256 = digest },
            [],
            [],
            taggedPack,
            cleanScripts,
            cleanFeatures,
            new EvalCertificate(digest, 1, 1.0, 0.5, 0.5, 0.0, 0, cleanFeatures.Length, cleanFeatures.Length, now, string.Empty, string.Empty),
            string.Empty,
            digest,
            cleanRules);
    }

    public static string ComputeDigest(
        SoftwareSkillManifest manifest, CompiledHeadBlobRef[]? compiledHeads, SkillWeightBlob[]? weightBlobs,
        GiExportedExpertisePack? expertise, SoftwareBehaviorScript[]? scripts, SoftwareFeatureFile[]? featureFiles)
        => ComputeDigest(manifest, compiledHeads, weightBlobs, expertise, scripts, featureFiles, ownerRules: null);

    public static string ComputeDigest(
        SoftwareSkillManifest manifest, CompiledHeadBlobRef[]? compiledHeads, SkillWeightBlob[]? weightBlobs,
        GiExportedExpertisePack? expertise, SoftwareBehaviorScript[]? scripts, SoftwareFeatureFile[]? featureFiles,
        SoftwareOwnerRule[]? ownerRules)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var sb = new StringBuilder(512);
        _ = sb.Append("skill-v1|").Append(manifest.SkillId).Append('|').Append(manifest.Publisher).Append('|')
            .Append(manifest.Version).Append('|').Append(manifest.Title).Append('|').Append(manifest.Summary)
            .Append('|').Append(manifest.Icon).Append('|').Append(manifest.Category);
        AppendHeadsAndBlobs(sb, manifest.RequiredEntityContracts, compiledHeads, weightBlobs);
        if (expertise is not null) { AppendExpertise(sb, expertise); }
        AppendScriptsAndRules(sb, scripts, featureFiles, manifest.ScreenAppKeys, ownerRules);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    private static void AppendHeadsAndBlobs(
        StringBuilder sb, string[]? requiredEntities, CompiledHeadBlobRef[]? compiledHeads, SkillWeightBlob[]? weightBlobs)
    {
        foreach (var entity in (requiredEntities ?? []).OrderBy(static e => e, StringComparer.Ordinal))
        { _ = sb.Append("|entity:").Append(entity); }
        foreach (var head in (compiledHeads ?? []).OrderBy(static h => h.HeadId, StringComparer.Ordinal))
        {
            _ = sb.Append(CultureInfo.InvariantCulture, $"|head:{head.HeadId}:{head.Domain}:{head.HeadKind}:{head.VectorTagProfile}:{head.ReaderRevision}:{head.Representation}:{head.Dimensions}:")
                .Append(CultureInfo.InvariantCulture, $"{head.Temperature:R}:{head.AbstentionThreshold:R}:{head.ReportEce:R}:{head.IsCalibrated}:{head.WeightsCasSha256}:{head.WeightsByteLength}");
            foreach (var action in head.Actions ?? []) { _ = sb.Append(":act=").Append(action); }
        }
        foreach (var blob in (weightBlobs ?? []).OrderBy(static b => b.CasSha256, StringComparer.Ordinal))
        { _ = sb.Append("|blob:").Append(blob.CasSha256).Append(':').Append(blob.BlobBase64); }
    }

    private static void AppendExpertise(StringBuilder sb, GiExportedExpertisePack expertise)
    {
        _ = sb.Append("|expertise:").Append(expertise.SourceTag);
        foreach (var z in (expertise.Zettels ?? []).OrderBy(static z => z.KnotId, StringComparer.Ordinal))
        {
            _ = sb.Append(CultureInfo.InvariantCulture, $"|z:{z.KnotId}:{z.Summary}:{(int)z.Modality}:{z.EnvironmentAnchor}:{z.QualityScore:R}");
            foreach (var tied in (z.TiedKnotIds ?? []).OrderBy(static t => t, StringComparer.Ordinal)) { _ = sb.Append(":tied=").Append(tied); }
        }
        foreach (var r in (expertise.Rules ?? []).OrderBy(static r => r.RuleId, StringComparer.Ordinal))
        {
            _ = sb.Append(CultureInfo.InvariantCulture, $"|r:{r.RuleId}:{r.CSharpExpressionSource}:{r.HierarchyLevel}:{r.VerificationScore:R}");
            foreach (var b in (r.ContextBindings ?? []).OrderBy(static b => b.Key, StringComparer.Ordinal).ThenBy(static b => b.Value, StringComparer.Ordinal))
            { _ = sb.Append(":bind=").Append(b.Key).Append('=').Append(b.Value); }
            foreach (var anchor in (r.KnotAnchors ?? []).OrderBy(static a => a, StringComparer.Ordinal)) { _ = sb.Append(":anchor=").Append(anchor); }
        }
    }

    private static void AppendScriptsAndRules(
        StringBuilder sb, SoftwareBehaviorScript[]? scripts, SoftwareFeatureFile[]? featureFiles,
        string[]? screenAppKeys, SoftwareOwnerRule[]? ownerRules)
    {
        foreach (var script in (scripts ?? []).OrderBy(static s => s.ScriptId, StringComparer.Ordinal))
        { _ = sb.Append("|script:").Append(script.ScriptId).Append(':').Append(script.Source); }
        foreach (var feature in (featureFiles ?? []).OrderBy(static f => f.Path, StringComparer.Ordinal))
        { _ = sb.Append("|feature:").Append(feature.Path).Append(':').Append(feature.Content); }
        foreach (var screenKey in (screenAppKeys ?? []).OrderBy(static k => k, StringComparer.Ordinal))
        { _ = sb.Append("|screen:").Append(screenKey); }
        foreach (var ownerRule in (ownerRules ?? []).OrderBy(static r => r.Subject, StringComparer.Ordinal).ThenBy(static r => r.RuleText, StringComparer.Ordinal))
        { _ = sb.Append("|rule:").Append(ownerRule.Subject).Append(':').Append(ownerRule.RuleText).Append(':').Append(ownerRule.Importance); }
    }
}
