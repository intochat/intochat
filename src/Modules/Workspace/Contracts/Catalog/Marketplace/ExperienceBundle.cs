using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using DigitalBrain.Contracts;
using IntoChat.OS.Modules.AI.Resonance;

namespace IntoChat.OS.Modules.Apps;

[GenerateSerializer, Alias("apps.experience-behavior-script")]
public sealed record ExperienceBehaviorScript(
    [property: Id(0)] string ScriptId,
    [property: Id(1)] string Source,
    [property: Id(2)] string? Sha256 = null);

[GenerateSerializer, Alias("apps.experience-feature-file")]
public sealed record ExperienceFeatureFile(
    [property: Id(0)] string Path,
    [property: Id(1)] string Content);

[GenerateSerializer, Alias("apps.experience-owner-rule")]
public sealed record ExperienceOwnerRule(
    [property: Id(0)] string Subject,
    [property: Id(1)] string RuleText,
    [property: Id(2)] int Importance = 9);

[GenerateSerializer, Alias("apps.experience-manifest")]
public sealed record ExperienceManifest(
    [property: Id(0)] string ExperienceId,
    [property: Id(1)] string Publisher,
    [property: Id(2)] string Version,
    [property: Id(3)] string Title,
    [property: Id(4)] string Summary,
    [property: Id(5)] string Icon,
    [property: Id(6)] string Category,
    [property: Id(7)] string[] ScreenAppKeys,
    [property: Id(8)] string[] RequiredContracts,
    [property: Id(9)] string Sha256,
    [property: Id(10)] int ScriptCount,
    [property: Id(11)] int FeatureCount,
    [property: Id(12)] int OwnerRuleCount,
    [property: Id(13)] bool IsPublic = true,
    [property: Id(14)] DateTimeOffset? PublishedAt = null);

[GenerateSerializer, Alias("apps.experience-share-payload")]
public sealed record ExperienceSharePayload(
    [property: Id(0)] string ExperienceId,
    [property: Id(1)] string Publisher,
    [property: Id(2)] string Title,
    [property: Id(3)] string Summary,
    [property: Id(4)] string Version,
    [property: Id(5)] string Icon,
    [property: Id(6)] int ScriptCount,
    [property: Id(7)] int ScreenCount,
    [property: Id(8)] string[] RequiredContracts,
    [property: Id(9)] string Sha256);

[GenerateSerializer, Alias("apps.experience-bundle")]
public sealed record ExperienceBundle(
    [property: Id(0)] ExperienceManifest Manifest,
    [property: Id(1)] ExperienceBehaviorScript[] Scripts,
    [property: Id(2)] ExperienceFeatureFile[] FeatureFiles,
    [property: Id(3)] ExperienceOwnerRule[] OwnerRules,
    [property: Id(4), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GiExportedExpertisePack? Expertise = null)
{
    [JsonIgnore]
    public string[] ScreenAppKeys => Manifest.ScreenAppKeys;

    [JsonIgnore]
    public string[] RequiredContracts => Manifest.RequiredContracts;

    [JsonIgnore]
    public string Sha256 => Manifest.Sha256;

    public static string NormalizeId(string publisher, string slug)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publisher);
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        return $"{publisher.Trim().ToLowerInvariant()}/{slug.Trim().ToLowerInvariant()}";
    }

    public static string ComputeSha256(
        string experienceId, string publisher, string version, string title, string summary, string icon, string category,
        ExperienceBehaviorScript[]? scripts, string[]? screenAppKeys, ExperienceFeatureFile[]? featureFiles,
        string[]? requiredContracts, ExperienceOwnerRule[]? ownerRules, GiExportedExpertisePack? expertise = null)
    {
        var sb = new StringBuilder(512);
        _ = sb.Append("exp-v1|").Append(experienceId).Append('|').Append(publisher).Append('|').Append(version)
            .Append('|').Append(title).Append('|').Append(summary).Append('|').Append(icon).Append('|').Append(category);
        AppendBundleItems(sb, scripts, screenAppKeys, featureFiles, requiredContracts, ownerRules);
        if (expertise is not null) { AppendExpertise(sb, expertise); }
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    private static void AppendBundleItems(
        StringBuilder sb, ExperienceBehaviorScript[]? scripts, string[]? screenAppKeys,
        ExperienceFeatureFile[]? featureFiles, string[]? requiredContracts, ExperienceOwnerRule[]? ownerRules)
    {
        foreach (var script in (scripts ?? []).OrderBy(static s => s.ScriptId, StringComparer.Ordinal))
        { _ = sb.Append("|script:").Append(script.ScriptId).Append(':').Append(script.Source); }
        foreach (var key in (screenAppKeys ?? []).OrderBy(static k => k, StringComparer.Ordinal))
        { _ = sb.Append("|screen:").Append(key); }
        foreach (var feature in (featureFiles ?? []).OrderBy(static f => f.Path, StringComparer.Ordinal))
        { _ = sb.Append("|feature:").Append(feature.Path).Append(':').Append(feature.Content); }
        foreach (var contract in (requiredContracts ?? []).OrderBy(static c => c, StringComparer.Ordinal))
        { _ = sb.Append("|contract:").Append(contract); }
        foreach (var rule in (ownerRules ?? []).OrderBy(static r => r.Subject, StringComparer.Ordinal).ThenBy(static r => r.RuleText, StringComparer.Ordinal))
        { _ = sb.Append("|rule:").Append(rule.Subject).Append(':').Append(rule.RuleText).Append(':').Append(rule.Importance); }
    }

    private static void AppendExpertise(StringBuilder sb, GiExportedExpertisePack expertise)
    {
        _ = sb.Append("|expertise:").Append(expertise.SourceTag);
        foreach (var zettel in (expertise.Zettels ?? []).OrderBy(static z => z.KnotId, StringComparer.Ordinal))
        {
            _ = sb.Append("|z:").Append(zettel.KnotId).Append(':').Append(zettel.Summary).Append(':').Append(zettel.QualityScore);
            foreach (var tied in (zettel.TiedKnotIds ?? []).OrderBy(static t => t, StringComparer.Ordinal))
            { _ = sb.Append(':').Append(tied); }
        }
        foreach (var r in (expertise.Rules ?? []).OrderBy(static r => r.RuleId, StringComparer.Ordinal))
        { _ = sb.Append("|r:").Append(r.RuleId).Append(':').Append(r.CSharpExpressionSource); }
    }

    public string ComputeSha256() => ComputeSha256(
        Manifest.ExperienceId, Manifest.Publisher, Manifest.Version, Manifest.Title, Manifest.Summary,
        Manifest.Icon, Manifest.Category, Scripts, ScreenAppKeys, FeatureFiles, RequiredContracts, OwnerRules, Expertise);

    public ExperienceBundle WithComputedDigest()
    {
        var scripts = (Scripts ?? []).Select(static s => s with
        {
            Sha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(s.Source ?? string.Empty))),
        }).ToArray();
        var screens = ScreenAppKeys ?? [];
        var features = FeatureFiles ?? [];
        var contracts = RequiredContracts ?? [];
        var rules = OwnerRules ?? [];
        var digest = ComputeSha256(
            Manifest.ExperienceId, Manifest.Publisher, Manifest.Version, Manifest.Title, Manifest.Summary,
            Manifest.Icon, Manifest.Category, scripts, screens, features, contracts, rules, Expertise);
        var nextManifest = Manifest with
        {
            ScreenAppKeys = screens,
            RequiredContracts = contracts,
            Sha256 = digest,
            ScriptCount = scripts.Length,
            FeatureCount = features.Length,
            OwnerRuleCount = rules.Length,
        };
        return new ExperienceBundle(nextManifest, scripts, features, rules, Expertise);
    }

    public static ExperienceBundle FromExportedExpertise(
        GiExportedExpertisePack pack, string publisher, string slug = "senior-expertise", string version = "1.0.0",
        string? title = null, string? summary = null, string icon = "sparkles", string category = "Engineering",
        ExperienceBehaviorScript[]? scripts = null, ExperienceFeatureFile[]? featureFiles = null,
        ExperienceOwnerRule[]? ownerRules = null, string[]? screenAppKeys = null, string[]? requiredContracts = null)
    {
        ArgumentNullException.ThrowIfNull(pack);
        ArgumentException.ThrowIfNullOrWhiteSpace(publisher);
        var cleanSlug = string.IsNullOrWhiteSpace(slug) ? "senior-expertise" : slug.Trim();
        if (cleanSlug.Contains('/', StringComparison.Ordinal)) { cleanSlug = cleanSlug[(cleanSlug.LastIndexOf('/') + 1)..]; }
        var normalizedId = NormalizeId(publisher, cleanSlug);
        var draftManifest = new ExperienceManifest(
            normalizedId, publisher.Trim().ToLowerInvariant(), string.IsNullOrWhiteSpace(version) ? "1.0.0" : version.Trim(),
            string.IsNullOrWhiteSpace(title) ? $"Senior Expertise ({cleanSlug})" : title.Trim(),
            string.IsNullOrWhiteSpace(summary) ? $"Portable Knot-GI expertise pack ({pack.Zettels.Length} Zettel-Knots, {pack.Rules.Length} verified rules)." : summary.Trim(),
            icon, category, screenAppKeys ?? [], requiredContracts ?? [], string.Empty,
            (scripts ?? []).Length, (featureFiles ?? []).Length, (ownerRules ?? []).Length);
        return new ExperienceBundle(draftManifest, scripts ?? [], featureFiles ?? [], ownerRules ?? [], pack with { SourceTag = normalizedId }).WithComputedDigest();
    }

    public ExperienceSharePayload ToSharePayload() => new(
        Manifest.ExperienceId, Manifest.Publisher, Manifest.Title, Manifest.Summary, Manifest.Version,
        Manifest.Icon, Scripts.Length, ScreenAppKeys.Length, RequiredContracts, Sha256);
}
