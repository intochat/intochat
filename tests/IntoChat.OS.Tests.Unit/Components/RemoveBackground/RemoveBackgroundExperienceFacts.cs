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
    public void RemoveBackgroundExperience_exposes_bundle_and_compiles_with_AppPackageCompiler()
    {
        _ = typeof(IEntityPerception).Assembly;
        _ = typeof(IDecisionGate).Assembly;
        _ = typeof(IArtCraftStudio).Assembly;
        _ = typeof(IConversation).Assembly;
        _ = typeof(RemoveBackgroundExperience).Assembly;

        var bundle = RemoveBackgroundExperience.ToExperienceBundle();
        Assert.Equal(RemoveBackgroundExperience.ExperienceId, bundle.Manifest.ExperienceId);
        Assert.Equal("Skill", bundle.Manifest.Category);
        Assert.DoesNotContain("ai.llm", bundle.RequiredContracts);
        Assert.Contains("ai.perception", bundle.RequiredContracts);
        Assert.Contains("ai.decision-gate", bundle.RequiredContracts);
        Assert.Contains("conversation", bundle.RequiredContracts);
        Assert.Contains("artcraft.studio", bundle.RequiredContracts);
        Assert.Equal(bundle.Sha256, bundle.ComputeSha256());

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
