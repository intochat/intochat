using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Apps.RemoveBackground;

namespace IntoChat.OS.Tests.Unit.Components.RemoveBackground;

public sealed class RemoveBackgroundExperienceFacts
{
    [Fact]
    public void RemoveBackgroundExperience_exposes_bundle_and_compiles_with_AppPackageCompiler()
    {
        _ = typeof(ILLM).Assembly;
        _ = typeof(IArtCraftStudio).Assembly;
        _ = typeof(IConversation).Assembly;
        _ = typeof(RemoveBackgroundExperience).Assembly;

        var bundle = RemoveBackgroundExperience.ToExperienceBundle();
        Assert.Equal(RemoveBackgroundExperience.ExperienceId, bundle.Manifest.ExperienceId);
        Assert.Equal("Skill", bundle.Manifest.Category);
        Assert.Contains("ai.llm", bundle.RequiredContracts);
        Assert.Contains("conversation", bundle.RequiredContracts);
        Assert.Contains("artcraft.studio", bundle.RequiredContracts);
        Assert.Contains("workspace.files", bundle.RequiredContracts);
        Assert.Equal(bundle.Sha256, bundle.ComputeSha256());

        var script = Assert.Single(bundle.Scripts);
        var compiled = AppPackageCompiler.Shared.CompileBehaviorScript(script.ScriptId, script.Source);
        Assert.True(compiled.Succeeded, $"Expected '{script.ScriptId}' to compile: {string.Join("; ", compiled.Errors)}");
        Assert.True(compiled.Capabilities.IsValid, string.Join("; ", compiled.Capabilities.ValidationErrors));
        Assert.Contains("ai.llm", compiled.Capabilities.ScopedContracts);
        Assert.Contains("conversation", compiled.Capabilities.ScopedContracts);
        Assert.Contains("artcraft.studio", compiled.Capabilities.ScopedContracts);
        Assert.Contains("workspace.files", compiled.Capabilities.ScopedContracts);
        Assert.Contains("conversation.experience-routed", compiled.Capabilities.SubscribedSignals);
    }
}
