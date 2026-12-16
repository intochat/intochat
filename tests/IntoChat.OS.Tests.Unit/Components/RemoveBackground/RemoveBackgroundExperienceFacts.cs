using IntoChat.OS.Apps.RemoveBackground;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Tests.Unit.Components.RemoveBackground;

public sealed class RemoveBackgroundExperienceFacts
{
    [Fact]
    public void RemoveBackgroundSkill_exposes_bundle_and_compiles_with_AppPackageCompiler()
    {
        _ = typeof(IEntityPerception).Assembly;
        _ = typeof(IDecisionGate).Assembly;
        _ = typeof(IArtCraftStudio).Assembly;
        _ = typeof(IConversation).Assembly;
        _ = typeof(RemoveBackgroundSkill).Assembly;

        var bundle = RemoveBackgroundSkill.Bundle;
        Assert.Equal(RemoveBackgroundSkill.SkillId, bundle.Manifest.SkillId);
        Assert.Equal("Skill", bundle.Manifest.Category);
        Assert.DoesNotContain("ai.llm", bundle.Manifest.RequiredEntityContracts);
        Assert.Contains("ai.perception", bundle.Manifest.RequiredEntityContracts);
        Assert.Contains("ai.decision-gate", bundle.Manifest.RequiredEntityContracts);
        Assert.Contains("conversation", bundle.Manifest.RequiredEntityContracts);
        Assert.Contains("artcraft.studio", bundle.Manifest.RequiredEntityContracts);
        Assert.True(SkillBundleSigning.VerifyBundleSignature(bundle, out _));
        Assert.True(BundlePrivacyAndSafetyScanner.Scan(bundle, requireSigned: true, requireFeatureFiles: true).Passed);

        var script = Assert.Single(bundle.Scripts);
        var compiled = AppPackageCompiler.Shared.CompileBehaviorScript(script.ScriptId, script.Source);
        Assert.True(compiled.Succeeded, $"Expected '{script.ScriptId}' to compile: {string.Join("; ", compiled.Errors)}");
        Assert.True(compiled.Capabilities.IsValid, string.Join("; ", compiled.Capabilities.ValidationErrors));
        Assert.DoesNotContain("ai.llm", compiled.Capabilities.ScopedContracts);
        Assert.Contains("ai.perception", compiled.Capabilities.ScopedContracts);
        Assert.Contains("ai.decision-gate", compiled.Capabilities.ScopedContracts);
        Assert.Contains("conversation", compiled.Capabilities.ScopedContracts);
        Assert.Contains("artcraft.studio", compiled.Capabilities.ScopedContracts);
        Assert.Contains("conversation.experience-routed", compiled.Capabilities.SubscribedSignals);
    }
}
