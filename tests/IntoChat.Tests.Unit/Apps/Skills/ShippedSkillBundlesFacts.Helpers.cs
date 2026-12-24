using IntoChat.Apps.Skills;
using IntoChat.Modules.Apps;

namespace IntoChat.Tests.Unit.Apps.Skills;

public sealed partial class ShippedSkillBundlesFacts
{
    private static void AssertExpectedMicroModelIds(IReadOnlyList<SoftwareSkillPackage> all)
    {
        string[] expectedIds =
        [
            "intochat/codebase-guardian",
            "intochat/senior-csharp-ddd-architect",
            "intochat/remove-background",
            "intochat/meeting-zettelkasten",
            "intochat/sales-icp-qualifier",
        ];
        foreach (var id in expectedIds)
        {
            Assert.Contains(all, b => string.Equals(b.Manifest.SkillId, id, StringComparison.Ordinal));
        }
    }

    private static void AssertValidMicroModelBundle(SoftwareSkillPackage bundle)
    {
        Assert.True(bundle.Manifest.TotalSizeBytes <= SoftwareSkillPackage.MaxBundleBytes, $"{bundle.Manifest.SkillId} exceeded 20 MiB.");
        Assert.True(SkillBundleSigning.VerifyBundleSignature(bundle, out var sigErr), $"{bundle.Manifest.SkillId}: {sigErr}");

        var scan = BundlePrivacyAndSafetyScanner.Scan(bundle, requireSigned: true, requireFeatureFiles: true);
        Assert.True(scan.Passed, $"{bundle.Manifest.SkillId} failed safety scan: {string.Join("; ", scan.Findings)}");
        Assert.True(bundle.EvalCertificate.BddTotalCount >= 1);
        Assert.Equal(bundle.EvalCertificate.BddTotalCount, bundle.EvalCertificate.BddPassedCount);
        Assert.Equal(0, bundle.EvalCertificate.FoilFalsePositives);

        Assert.NotNull(bundle.Expertise);
        Assert.True(bundle.Expertise!.Zettels.Length >= 2, $"{bundle.Manifest.SkillId} needs >= 2 Zettels.");
        AssertScriptsCompileSafely(bundle);
    }

    private static void AssertScriptsCompileSafely(SoftwareSkillPackage bundle)
    {
        Assert.NotEmpty(bundle.Scripts);
        foreach (var script in bundle.Scripts)
        {
            var inspected = StaticBehaviorScriptInspector.Shared.CompileBehaviorScriptAsync(script.ScriptId, script.Source).GetAwaiter().GetResult();
            Assert.True(inspected.Succeeded, $"{bundle.Manifest.SkillId} script '{script.ScriptId}' failed safety inspection: {string.Join("; ", inspected.Errors)}");
        }
    }

    private static void AssertExpectedCapabilityPacks()
    {
        string[] expectedCapabilityPacks =
        [
            LottieCreatorSkill.SkillId,
            "intochat/engineering",
        ];
        foreach (var packId in expectedCapabilityPacks)
        {
            Assert.Contains(ShippedSkillCatalog.CapabilityPacks, b => string.Equals(b.Manifest.SkillId, packId, StringComparison.Ordinal));
        }
    }

    private static void AssertValidCapabilityPackBundle(SoftwareSkillPackage pack)
    {
        Assert.True(SkillBundleSigning.VerifyBundleSignature(pack, out var packSigErr), $"{pack.Manifest.SkillId}: {packSigErr}");
        if (!string.Equals(pack.Manifest.SkillId, LottieCreatorSkill.SkillId, StringComparison.Ordinal))
        {
            var packScan = BundlePrivacyAndSafetyScanner.Scan(pack, requireSigned: true, requireFeatureFiles: true);
            Assert.True(packScan.Passed, $"{pack.Manifest.SkillId} failed safety scan: {string.Join("; ", packScan.Findings)}");
        }
        AssertScriptsCompileSafely(pack);
    }

    private static void AssertGuardianDigestBackwardCompatibility()
    {
        var guardian = CodebaseGuardianSkill.Bundle;
        var legacyDigest = SoftwareSkillPackage.ComputeDigest(
            guardian.Manifest, guardian.CompiledHeads, guardian.WeightBlobs,
            guardian.Expertise, guardian.Scripts, guardian.FeatureFiles);
        var unifiedEmptyDigest = SoftwareSkillPackage.ComputeDigest(
            guardian.Manifest with { ScreenAppKeys = [], OwnerRuleCount = 0 },
            guardian.CompiledHeads, guardian.WeightBlobs, guardian.Expertise,
            guardian.Scripts, guardian.FeatureFiles, ownerRules: []);
        Assert.Equal(legacyDigest, unifiedEmptyDigest);
        Assert.Equal(guardian.Sha256, legacyDigest);
    }
}
