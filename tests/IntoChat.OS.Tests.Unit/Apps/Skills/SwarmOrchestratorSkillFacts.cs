using IntoChat.OS.Apps.Skills;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Apps.Skills;

public sealed class SwarmOrchestratorSkillFacts
{
    [Fact]
    public void SwarmOrchestratorSkill_IsRegisteredSignedSafe_AndBothScriptsCompileCleanly()
    {
        var bundle = ShippedSkillCatalog.FindById(SwarmOrchestratorSkill.SkillId);
        Assert.NotNull(bundle);
        Assert.Equal(SwarmOrchestratorSkill.SkillId, bundle!.Manifest.SkillId);
        Assert.Contains("app.swarm", bundle.Manifest.ScreenAppKeys ?? []);
        Assert.Contains("ai.work", bundle.Manifest.RequiredEntityContracts);
        Assert.Contains("ai.swarm-board", bundle.Manifest.RequiredEntityContracts);

        Assert.True(SkillBundleSigning.VerifyBundleSignature(bundle, out var sigErr), sigErr);
        var scan = BundlePrivacyAndSafetyScanner.Scan(bundle, requireSigned: true, requireFeatureFiles: true);
        Assert.True(scan.Passed, string.Join("; ", scan.Findings));

        Assert.Equal(2, bundle.Scripts.Length);
        Assert.Contains(bundle.Scripts, static s => s.ScriptId == SwarmOrchestratorSkill.MentionRouterScriptId);
        Assert.Contains(bundle.Scripts, static s => s.ScriptId == SwarmOrchestratorSkill.WorkRollupScriptId);

        foreach (var script in bundle.Scripts)
        {
            var compiled = AppPackageCompiler.Shared.CompileBehaviorScript(script.ScriptId, script.Source);
            Assert.True(compiled.Succeeded, $"Script '{script.ScriptId}' failed Roslyn compile: {string.Join("; ", compiled.Errors)}");
            Assert.Empty(PeMetadataSafetyVerifier.VerifyAdmittedSurfaceAndNoPInvoke(compiled.AssemblyBytes));
        }

        Assert.Single(bundle.FeatureFiles);
        Assert.True(bundle.EvalCertificate.BddTotalCount >= 2);
        Assert.Equal(bundle.EvalCertificate.BddTotalCount, bundle.EvalCertificate.BddPassedCount);
    }
}
