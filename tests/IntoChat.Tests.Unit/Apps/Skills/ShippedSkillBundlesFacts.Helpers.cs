using IntoChat.Apps.Skills;
using IntoChat.Modules.Apps;

namespace IntoChat.Tests.Unit.Apps.Skills;

public sealed partial class ShippedSkillBundlesFacts
{
    private static void AssertExpectedMicroModelIds(IReadOnlyList<SkillBundle> all)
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

    private static void AssertValidMicroModelBundle(SkillBundle bundle)
    {
        Assert.True(bundle.Manifest.TotalSizeBytes <= SkillBundle.MaxBundleBytes, $"{bundle.Manifest.SkillId} exceeded 20 MiB.");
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

    private static void AssertScriptsCompileSafely(SkillBundle bundle)
    {
        Assert.NotEmpty(bundle.Scripts);
        foreach (var script in bundle.Scripts)
        {
            var compiled = AppPackageCompiler.Shared.CompileBehaviorScript(script.ScriptId, script.Source);
            Assert.True(compiled.Succeeded, $"{bundle.Manifest.SkillId} script '{script.ScriptId}' failed Roslyn compile: {string.Join("; ", compiled.Errors)}");
            Assert.Empty(IntoChat.Provisioning.Sandbox.PeAssemblyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(compiled.AssemblyBytes));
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

    private static void AssertValidCapabilityPackBundle(SkillBundle pack)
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
        var legacyDigest = SkillBundle.ComputeDigest(
            guardian.Manifest, guardian.CompiledHeads, guardian.WeightBlobs,
            guardian.Expertise, guardian.Scripts, guardian.FeatureFiles);
        var unifiedEmptyDigest = SkillBundle.ComputeDigest(
            guardian.Manifest with { ScreenAppKeys = [], OwnerRuleCount = 0 },
            guardian.CompiledHeads, guardian.WeightBlobs, guardian.Expertise,
            guardian.Scripts, guardian.FeatureFiles, ownerRules: []);
        Assert.Equal(legacyDigest, unifiedEmptyDigest);
        Assert.Equal(guardian.Sha256, legacyDigest);
    }
}
