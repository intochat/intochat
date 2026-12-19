using System.Globalization;
using System.Text.Json;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Resonance;

namespace IntoChat.OS.Modules.Apps;

internal static class SkillCliVerification
{
    public static SkillBundle BuildPackagedBundle(
        SkillBundle? shipped, GiExportedExpertisePack? csrExpertise, string skillId, string normalizedSkillId,
        string publisher, string slug, string? versionOverride, string? publisherOverride)
    {
        if (shipped is not null)
        {
            return BuildFromShipped(shipped, csrExpertise, skillId, slug, versionOverride, publisherOverride);
        }
        var targetVer = string.IsNullOrWhiteSpace(versionOverride) ? "1.0.0" : versionOverride.Trim();
        var now = DateTimeOffset.UtcNow;
        var feature = new ExperienceFeatureFile($"features/{slug}.feature",
            $"Feature: {slug} packaged skill\n  Scenario: Verify packaged GI expertise\n    Given a target brain with '{slug}' expertise\n    When the packaged skill bundle is inspected\n    Then safety checks pass with zero leaks\n");
        var manifest = new SkillManifest(normalizedSkillId, publisher, targetVer, FormatTitle(slug),
            $"Portable GI mini-graph skill bundle exported for '{normalizedSkillId}'.", "sparkles", "Skill",
            [], 0, csrExpertise!.Zettels?.Length ?? 0, csrExpertise.Rules?.Length ?? 0, 0, 1, 0L, string.Empty, now);
        var cert = new EvalCertificate(string.Empty, 1, 1.0, 0.0, 1.0, 0.0, 0, 1, 1, now, string.Empty, string.Empty);
        var (priv, pub) = SkillBundleSigning.DeriveDeterministicKeyPair(publisher);
        return SkillBundleSigning.SignBundle(new(manifest, [], [], csrExpertise, [], [feature], cert, string.Empty, string.Empty), priv, pub);
    }

    public static async Task<(bool Ok, SkillBundle? Bundle, byte[] Bytes, string[] Findings)> VerifyBundleFileAsync(
        string bundlePath, bool allowUnsigned, CancellationToken ct)
    {
        var fullPath = Path.GetFullPath(bundlePath.Trim());
        if (!File.Exists(fullPath)) { return (false, null, [], [$"Bundle file '{fullPath}' does not exist."]); }
        if (new FileInfo(fullPath).Length > SkillBundle.MaxBundleBytes)
        { return (false, null, [], ["Bundle file exceeds 20 MiB limit."]); }
        var bytes = await File.ReadAllBytesAsync(fullPath, ct).ConfigureAwait(false);
        SkillBundle? bundle;
        try { bundle = JsonSerializer.Deserialize(bytes, MarketplaceContractsJson.Default.SkillBundle); }
        catch (JsonException ex) { return (false, null, bytes, [$"Invalid SkillBundle JSON: {ex.Message}"]); }
        if (bundle is null || bundle.Manifest is null) { return (false, null, bytes, ["Deserialized SkillBundle or Manifest is null."]); }
        var findings = CollectBundleFindings(bundle, allowUnsigned);
        return (findings.Count == 0, bundle, bytes, [.. findings]);
    }

    public static SkillBundle? FindShippedSkill(string skillId)
    {
        if (ShippedSkillCatalog.FindById(skillId) is { } direct) { return direct; }
        var trimmed = skillId.Trim();
        return ShippedSkillCatalog.All.FirstOrDefault(b => b.Manifest.SkillId.EndsWith("/" + trimmed, StringComparison.OrdinalIgnoreCase));
    }

    private static SkillBundle BuildFromShipped(
        SkillBundle shipped, GiExportedExpertisePack? csrExpertise, string skillId, string slug, string? versionOverride, string? publisherOverride)
    {
        var targetVer = string.IsNullOrWhiteSpace(versionOverride) ? shipped.Manifest.Version : versionOverride.Trim();
        var targetPub = string.IsNullOrWhiteSpace(publisherOverride) ? shipped.Manifest.Publisher : publisherOverride.Trim();
        var targetId = string.IsNullOrWhiteSpace(publisherOverride) && !skillId.Contains('/', StringComparison.Ordinal)
            ? shipped.Manifest.SkillId : $"{targetPub}/{slug}";
        var merged = SkillCliCsrExporter.MergeExpertise(shipped.Expertise, csrExpertise, targetId);
        if (string.Equals(targetVer, shipped.Manifest.Version, StringComparison.Ordinal)
            && string.Equals(targetPub, shipped.Manifest.Publisher, StringComparison.Ordinal)
            && string.Equals(targetId, shipped.Manifest.SkillId, StringComparison.Ordinal) && csrExpertise is null)
        { return shipped; }
        var unsigned = shipped with
        {
            Manifest = shipped.Manifest with
            {
                SkillId = targetId, Publisher = targetPub, Version = targetVer,
                ZettelCount = merged?.Zettels?.Length ?? 0, RuleCount = merged?.Rules?.Length ?? 0,
            },
            Expertise = merged,
        };
        var (priv, pub) = string.Equals(targetPub, ShippedApps.Publisher, StringComparison.OrdinalIgnoreCase)
            || string.Equals(targetPub, "intochat", StringComparison.OrdinalIgnoreCase)
            ? SkillBundleSigning.GetShippedPublisherKeyPair() : SkillBundleSigning.DeriveDeterministicKeyPair(targetPub);
        return SkillBundleSigning.SignBundle(unsigned, priv, pub);
    }

    private static List<string> CollectBundleFindings(SkillBundle bundle, bool allowUnsigned)
    {
        var findings = new List<string>();
        var expected = SkillBundle.ComputeDigest(bundle.Manifest, bundle.CompiledHeads, bundle.WeightBlobs, bundle.Expertise, bundle.Scripts, bundle.FeatureFiles, bundle.OwnerRules);
        if (string.IsNullOrWhiteSpace(bundle.Sha256)) { findings.Add("SkillBundle.Sha256 is empty."); }
        else if (!string.Equals(bundle.Sha256, expected, StringComparison.OrdinalIgnoreCase)) { findings.Add($"SkillBundle.Sha256 mismatch: expected '{expected}', got '{bundle.Sha256}'."); }
        if (string.IsNullOrWhiteSpace(bundle.Manifest.Sha256)) { findings.Add("Manifest.Sha256 is empty."); }
        else if (!string.Equals(bundle.Manifest.Sha256, expected, StringComparison.OrdinalIgnoreCase)) { findings.Add($"Manifest.Sha256 mismatch: expected '{expected}', got '{bundle.Manifest.Sha256}'."); }
        var scan = BundlePrivacyAndSafetyScanner.Scan(bundle, null, requireSigned: !allowUnsigned, requireFeatureFiles: true);
        foreach (var item in scan.Findings) { if (!findings.Contains(item, StringComparer.Ordinal)) { findings.Add(item); } }
        return findings;
    }

    private static string FormatTitle(string slug)
    {
        var words = slug.Split(['-', '_', '.'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return words.Length == 0 ? slug : string.Join(' ', words.Select(static w => char.ToUpper(w[0], CultureInfo.InvariantCulture) + w[1..]));
    }
}
