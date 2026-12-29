using IntoChat.Sdk.Sandbox.Marketplace;
using System.Globalization;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Resonance;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

internal static class SkillCliVerification
{
    public static SoftwareSkillPackage BuildPackagedBundle(
        SoftwareSkillPackage? shipped, GiExportedExpertisePack? csrExpertise, string skillId, string normalizedSkillId,
        string publisher, string slug, string? versionOverride, string? publisherOverride, TimeProvider? clock = null)
    {
        if (shipped is not null)
        {
            return BuildFromShipped(shipped, csrExpertise, skillId, slug, versionOverride, publisherOverride);
        }
        var targetVer = string.IsNullOrWhiteSpace(versionOverride) ? "1.0.0" : versionOverride.Trim();
        var now = (clock ?? TimeProvider.System).GetUtcNow();
        var feature = new SoftwareFeatureFile($"features/{slug}.feature",
            $"Feature: {slug} packaged skill\n  Scenario: Verify packaged GI expertise\n    Given a target brain with '{slug}' expertise\n    When the packaged skill bundle is inspected\n    Then safety checks pass with zero leaks\n");
        var manifest = new SoftwareSkillManifest(normalizedSkillId, publisher, targetVer, FormatTitle(slug),
            $"Portable GI mini-graph skill bundle exported for '{normalizedSkillId}'.", "sparkles", "Skill",
            [], 0, csrExpertise!.Zettels?.Length ?? 0, csrExpertise.Rules?.Length ?? 0, 0, 1, 0L, string.Empty, now);
        var cert = new EvalCertificate(string.Empty, 1, 1.0, 0.0, 1.0, 0.0, 0, 1, 1, now, string.Empty, string.Empty);
        var (priv, pub) = SkillBundleSigning.GenerateRandomKeyPair();
        return SkillBundleSigning.SignBundle(new(manifest, [], [], csrExpertise, [], [feature], cert, string.Empty, string.Empty), priv, pub);
    }

    public static async Task<(bool Ok, SoftwareSkillPackage? Bundle, byte[] Bytes, string[] Findings)> VerifyBundleFileAsync(
        string bundlePath, bool allowUnsigned, CancellationToken ct, ISkillSignerTrustStore? trustStore = null)
    {
        var fullPath = Path.GetFullPath(bundlePath.Trim());
        if (!File.Exists(fullPath)) { return (false, null, [], [$"Bundle file '{fullPath}' does not exist."]); }
        if (new FileInfo(fullPath).Length > SoftwareSkillPackage.MaxBundleBytes)
        { return (false, null, [], ["Bundle file exceeds 20 MiB limit."]); }
        var bytes = await File.ReadAllBytesAsync(fullPath, ct).ConfigureAwait(false);
        SoftwareSkillPackage? bundle;
        try { bundle = JsonSerializer.Deserialize(bytes, MarketplaceContractsJson.Default.SoftwareSkillPackage); }
        catch (JsonException ex) { return (false, null, bytes, [$"Invalid SkillBundle JSON: {ex.Message}"]); }
        if (bundle is null || bundle.Manifest is null) { return (false, null, bytes, ["Deserialized SkillBundle or Manifest is null."]); }
        var findings = CollectBundleFindings(bundle, allowUnsigned, trustStore ?? InMemorySkillSignerTrustStore.Empty);
        return (findings.Count == 0, bundle, bytes, [.. findings]);
    }

    public static SoftwareSkillPackage? FindShippedSkill(string skillId)
        => string.IsNullOrWhiteSpace(skillId) ? null : SkillCliBootstrap.ShippedSkillResolver?.Invoke(skillId.Trim());

    private static SoftwareSkillPackage BuildFromShipped(
        SoftwareSkillPackage shipped, GiExportedExpertisePack? csrExpertise, string skillId, string slug, string? versionOverride, string? publisherOverride)
    {
        var targetVer = string.IsNullOrWhiteSpace(versionOverride) ? shipped.Manifest.Version : versionOverride.Trim();
        var targetPub = string.IsNullOrWhiteSpace(publisherOverride) ? shipped.Manifest.Publisher : publisherOverride.Trim();
        var targetId = string.IsNullOrWhiteSpace(publisherOverride) && !skillId.Contains('/', StringComparison.Ordinal)
            ? shipped.Manifest.SkillId : $"{targetPub}/{slug}";
        var merged = MergeExpertise(shipped.Expertise, csrExpertise, targetId);
        if (string.Equals(targetVer, shipped.Manifest.Version, StringComparison.Ordinal)
            && string.Equals(targetPub, shipped.Manifest.Publisher, StringComparison.Ordinal)
            && string.Equals(targetId, shipped.Manifest.SkillId, StringComparison.Ordinal) && csrExpertise is null)
        { return shipped; }
        var unsigned = shipped with
        {
            Manifest = shipped.Manifest with
            {
                SkillId = targetId,
                Publisher = targetPub,
                Version = targetVer,
                ZettelCount = merged?.Zettels?.Length ?? 0,
                RuleCount = merged?.Rules?.Length ?? 0,
            },
            Expertise = merged,
        };
        var (priv, pub) = SkillBundleSigning.GenerateRandomKeyPair();
        return SkillBundleSigning.SignBundle(unsigned, priv, pub);
    }

    private static List<string> CollectBundleFindings(SoftwareSkillPackage bundle, bool allowUnsigned, ISkillSignerTrustStore trustStore)
    {
        var findings = new List<string>();
        var expected = SoftwareSkillPackage.ComputeDigest(bundle.Manifest, bundle.CompiledHeads, bundle.WeightBlobs, bundle.Expertise, bundle.Scripts, bundle.FeatureFiles, bundle.OwnerRules);
        if (string.IsNullOrWhiteSpace(bundle.Sha256)) { findings.Add("SkillBundle.Sha256 is empty."); }
        else if (!string.Equals(bundle.Sha256, expected, StringComparison.OrdinalIgnoreCase)) { findings.Add($"SkillBundle.Sha256 mismatch: expected '{expected}', got '{bundle.Sha256}'."); }
        if (string.IsNullOrWhiteSpace(bundle.Manifest.Sha256)) { findings.Add("Manifest.Sha256 is empty."); }
        else if (!string.Equals(bundle.Manifest.Sha256, expected, StringComparison.OrdinalIgnoreCase)) { findings.Add($"Manifest.Sha256 mismatch: expected '{expected}', got '{bundle.Manifest.Sha256}'."); }
        var scan = BundlePrivacyAndSafetyScanner.Scan(bundle, null, requireSigned: !allowUnsigned, requireFeatureFiles: true, trustStore: trustStore);
        foreach (var item in scan.Findings) { if (!findings.Contains(item, StringComparer.Ordinal)) { findings.Add(item); } }
        return findings;
    }

    private static string FormatTitle(string slug)
    {
        var words = slug.Split(['-', '_', '.'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return words.Length == 0 ? slug : string.Join(' ', words.Select(static w => char.ToUpper(w[0], CultureInfo.InvariantCulture) + w[1..]));
    }

    private static GiExportedExpertisePack? MergeExpertise(GiExportedExpertisePack? basePack, GiExportedExpertisePack? extraPack, string sourceTag)
    {
        if (extraPack is null) { return basePack; }
        var zettels = new Dictionary<string, GiExportedZettel>(StringComparer.Ordinal);
        foreach (var z in basePack?.Zettels ?? []) { zettels[z.KnotId] = z; }
        foreach (var z in extraPack.Zettels ?? []) { zettels[z.KnotId] = z; }
        var rules = new Dictionary<string, GiExportedRule>(StringComparer.Ordinal);
        foreach (var r in basePack?.Rules ?? []) { rules[r.RuleId] = r; }
        foreach (var r in extraPack.Rules ?? []) { rules[r.RuleId] = r; }
        return new(sourceTag, Math.Max(basePack?.ExportedAtUnixMs ?? 0L, extraPack.ExportedAtUnixMs), [.. zettels.Values], [.. rules.Values]);
    }
}
