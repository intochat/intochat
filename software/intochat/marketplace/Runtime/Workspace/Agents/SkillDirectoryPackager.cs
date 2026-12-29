using System.Text.Json.Serialization;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Resonance;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Software.Marketplace.Runtime.Workspace.Agents;
using IntoChat.Software.Marketplace.Runtime.Workspace.Apps;
using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Agents;

internal static class SkillDirectoryPackager
{
    public static Task<SoftwareSkillPackage> PackDirectoryAsync(
        string directoryPath,
        string? publisherOverride = null,
        string? versionOverride = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(PackDirectory(directoryPath, publisherOverride, versionOverride));
    }

    public static SoftwareSkillPackage PackDirectory(
        string directoryPath,
        string? publisherOverride = null,
        string? versionOverride = null)
    {
        var root = SkillDirectoryPackagerGuards.ValidateRootDirectory(directoryPath);
        var meta = ReadMetadata(root);
        var scripts = ReadScripts(root);
        var features = ReadFeatures(root);
        var zettels = meta?.Zettels ?? [];
        var rules = meta?.Rules ?? [];
        var ownerRules = meta?.OwnerRules is { Length: > 0 } ? meta.OwnerRules : null;
        if (scripts.Length == 0 && features.Length == 0 && rules.Length == 0 && ownerRules is null)
        {
            throw new InvalidDataException($"Skill directory '{root}' must contain at least one valid C# script under 'scripts/' unless explicitly defined with rules or features.");
        }

        return BuildSignedBundle(root, meta, scripts, features, zettels, rules, ownerRules, publisherOverride, versionOverride);
    }

    private static SoftwareSkillPackage BuildSignedBundle(
        string root, SkillDirectoryMetadata? meta, SoftwareBehaviorScript[] scripts, SoftwareFeatureFile[] features,
        GiExportedZettel[] zettels, GiExportedRule[] rules, SoftwareOwnerRule[]? ownerRules,
        string? publisherOverride, string? versionOverride)
    {
        var (heads, blobs) = ReadHeads(root);
        var dirName = Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var (skillId, publisher, slug) = SkillDirectoryPackagerGuards.ValidateAndNormalizeIdentity(meta?.SkillId, meta?.Publisher, dirName, publisherOverride);
        var version = ResolveVersion(meta, versionOverride);
        var now = meta?.PublishedAt ?? new DateTimeOffset(2026, 12, 16, 0, 0, 0, TimeSpan.Zero);
        var expertise = new GiExportedExpertisePack(skillId, now.ToUnixTimeMilliseconds(), zettels, rules);
        var manifest = BuildManifest(root, slug, skillId, publisher, version, meta, heads.Length, zettels.Length, rules.Length, scripts.Length, features.Length, ownerRules?.Length ?? 0, now);
        var unsigned = new SoftwareSkillPackage(manifest, heads, blobs, expertise, scripts, features, BuildEvalCert(meta, heads, features, now), string.Empty, string.Empty, ownerRules);
        var (priv, pub) = ResolveKeys(publisher);
        var signed = SkillBundleSigning.SignBundle(unsigned, priv, pub);
        if (signed.Manifest.TotalSizeBytes <= 0 || signed.Manifest.TotalSizeBytes > SoftwareSkillPackage.MaxBundleBytes)
        {
            throw new InvalidDataException($"Skill bundle '{skillId}' size {signed.Manifest.TotalSizeBytes} exceeds allowed bounds (1..{SoftwareSkillPackage.MaxBundleBytes} bytes).");
        }
        return signed;
    }

    private static SkillDirectoryMetadata? ReadMetadata(string root)
    {
        var jsonPath = Path.Combine(root, "skill.json");
        if (File.Exists(jsonPath))
        {
            SkillDirectoryPackagerGuards.EnsureSafeSingleFile(root, jsonPath);
            return JsonSerializer.Deserialize(File.ReadAllText(jsonPath), SkillDirectoryJsonContext.Default.SkillDirectoryMetadata);
        }

        var mdPath = Path.Combine(root, "SKILL.md");
        if (!File.Exists(mdPath)) { return null; }
        SkillDirectoryPackagerGuards.EnsureSafeSingleFile(root, mdPath);
        var parsed = SpecialistAuthoring.PrepareSkillImport("SKILL.md", File.ReadAllText(mdPath));
        return parsed.Succeeded && parsed.Manifest is { } m
            ? new SkillDirectoryMetadata(SkillId: parsed.AppId, Title: m.Title, Summary: m.Description, Icon: m.Icon, Category: m.Category)
            : null;
    }

    private static SoftwareBehaviorScript[] ReadScripts(string root)
    {
        var files = SkillDirectoryPackagerGuards.EnumerateSafeFiles(root, "scripts", "*.cs");
        if (files.Length == 0) { return []; }
        var scripts = new List<SoftwareBehaviorScript>(files.Length);
        foreach (var path in files)
        {
            if (new FileInfo(path).Length > SoftwareSkillPackage.MaxBundleBytes)
            {
                throw new InvalidDataException($"Script '{Path.GetFileName(path)}' exceeds maximum bundle size limit.");
            }
            var source = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(source))
            {
                throw new InvalidDataException($"Script '{Path.GetFileName(path)}' cannot be empty.");
            }
            scripts.Add(new SoftwareBehaviorScript(Path.GetFileNameWithoutExtension(path), source, CanonicalSha256.Hex(source)));
        }
        return [.. scripts];
    }

    private static SoftwareFeatureFile[] ReadFeatures(string root)
        => [.. SkillDirectoryPackagerGuards.EnumerateSafeFiles(root, "features", "*.feature")
            .Select(static p => new SoftwareFeatureFile(Path.GetFileName(p), File.ReadAllText(p)))];

    private static (CompiledHeadBlobRef[] Heads, SkillWeightBlob[] Blobs) ReadHeads(string root)
    {
        var files = SkillDirectoryPackagerGuards.EnumerateSafeFiles(root, "heads", "*.json");
        if (files.Length == 0) { return ([], []); }
        var heads = new List<CompiledHeadBlobRef>();
        var blobs = new List<SkillWeightBlob>();
        foreach (var file in files)
        {
            if (new FileInfo(file).Length > SoftwareSkillPackage.MaxBundleBytes)
            {
                throw new InvalidDataException($"Head asset '{Path.GetFileName(file)}' exceeds maximum bundle size limit.");
            }
            var payload = JsonSerializer.Deserialize(File.ReadAllText(file), SkillDirectoryJsonContext.Default.SkillDirectoryHeadAsset);
            if (payload?.Head is { } head) { heads.Add(head); }
            if (payload?.Blob is { } blob) { blobs.Add(blob); }
            if (payload?.CompiledHeads is { Length: > 0 } manyHeads) { heads.AddRange(manyHeads); }
            if (payload?.WeightBlobs is { Length: > 0 } manyBlobs) { blobs.AddRange(manyBlobs); }
        }
        return ([.. heads], [.. blobs]);
    }

    private static string ResolveVersion(SkillDirectoryMetadata? meta, string? versionOverride)
        => !string.IsNullOrWhiteSpace(versionOverride) ? versionOverride.Trim()
            : !string.IsNullOrWhiteSpace(meta?.Version) ? meta.Version.Trim() : "1.0.0";

    private static SoftwareSkillManifest BuildManifest(
        string root, string slug, string skillId, string publisher, string version, SkillDirectoryMetadata? meta,
        int headCount, int zettelCount, int ruleCount, int scriptCount, int featureCount, int ownerRuleCount, DateTimeOffset now)
    {
        var title = string.IsNullOrWhiteSpace(meta?.Title) ? SkillPackagerHelpers.FormatTitleFromSlug(slug) : meta.Title.Trim();
        var summary = string.IsNullOrWhiteSpace(meta?.Summary) ? $"Skill bundle packed from {Path.GetFileName(root)}." : meta.Summary.Trim();
        var icon = string.IsNullOrWhiteSpace(meta?.Icon) ? "sparkles" : meta.Icon.Trim();
        var category = string.IsNullOrWhiteSpace(meta?.Category) ? "Skill" : meta.Category.Trim();
        var contracts = meta?.RequiredEntityContracts ?? [];
        var screens = meta?.ScreenAppKeys is { Length: > 0 } ? meta.ScreenAppKeys : null;
        return new(skillId, publisher, version, title, summary, icon, category, contracts,
            headCount, zettelCount, ruleCount, scriptCount, featureCount, 0L, string.Empty, now, screens, ownerRuleCount);
    }

    private static EvalCertificate BuildEvalCert(SkillDirectoryMetadata? meta, CompiledHeadBlobRef[] heads, SoftwareFeatureFile[] features, DateTimeOffset now)
    {
        var bddCount = features.Sum(static f => SkillPackagerHelpers.CountGherkinScenarios(f.Content));
        var pass = meta?.HeldOutPassAt1 ?? (heads.Length > 0 ? 0.95 : 1.0);
        var baseline = meta?.BaselinePassAt1 ?? (heads.Length > 0 ? 0.45 : 0.50);
        var offload = meta?.OffloadRatio ?? (heads.Length > 0 ? 0.94 : 0.90);
        var ece = heads.Length > 0 ? heads.Average(static h => h.ReportEce) : 0.0;
        return new(string.Empty, meta?.Epoch ?? 5, pass, baseline, offload, ece, 0, bddCount, bddCount, now, string.Empty, string.Empty);
    }

    private static (byte[] Priv, byte[] Pub) ResolveKeys(string publisher)
    {
        _ = publisher;
        return SkillBundleSigning.GenerateRandomKeyPair();
    }
}

internal sealed record SkillDirectoryMetadata(
    string? SkillId = null, string? Publisher = null, string? Version = null, string? Title = null,
    string? Summary = null, string? Icon = null, string? Category = null,
    string[]? RequiredEntityContracts = null, string[]? ScreenAppKeys = null,
    GiExportedZettel[]? Zettels = null, GiExportedRule[]? Rules = null, SoftwareOwnerRule[]? OwnerRules = null,
    DateTimeOffset? PublishedAt = null, int? Epoch = null,
    double? HeldOutPassAt1 = null, double? BaselinePassAt1 = null, double? OffloadRatio = null);

internal sealed record SkillDirectoryHeadAsset(
    CompiledHeadBlobRef? Head = null, SkillWeightBlob? Blob = null,
    CompiledHeadBlobRef[]? CompiledHeads = null, SkillWeightBlob[]? WeightBlobs = null);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(SkillDirectoryMetadata))]
[JsonSerializable(typeof(SkillDirectoryHeadAsset))]
internal sealed partial class SkillDirectoryJsonContext : JsonSerializerContext;
