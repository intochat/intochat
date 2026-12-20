using System.Collections.Immutable;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Modules.AI.Tests.Unit.Models;

public sealed class AntigravityModelCatalogFacts
{
    private static readonly string[] ExpectedAntigravityIds =
    [
        "gemini-4-neon-low",
        "gemini-4-carbon-low",
        "gemini-helium-low",
    ];

    [Fact]
    public void CatalogExcludesForbiddenHydrogenModelByR4Policy()
    {
        Assert.DoesNotContain(KnownModels.All, static c => c.Id.Value.Contains("hydrogen", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void EvaluateAvailabilityMarksAllFourAntigravityModelsReadyWhenConfigured()
    {
        var readiness = new ProviderReadiness(
            [AiProvider.Antigravity],
            TypeSafeReady: false,
            HasHostChatClient: false);
        var availability = ModelAvailabilityEvaluator.EvaluateAvailability(
            new AIOptions(),
            LocalRuntimeSnapshot.Empty,
            readiness);

        foreach (var id in ExpectedAntigravityIds)
        {
            var entry = Assert.Single(availability, a => string.Equals(a.Model.Value, id, StringComparison.OrdinalIgnoreCase));
            Assert.True(entry.Ready, $"Expected {id} to be Ready=true when Antigravity is configured.");
            Assert.Null(entry.Reason);
        }
    }

    [Fact]
    public void ChatWorkspaceBuildModelCatalogIncludesAllFourAntigravityModelsAsReady()
    {
        var readiness = new ProviderReadiness(
            [AiProvider.Antigravity],
            TypeSafeReady: false,
            HasHostChatClient: false);
        var availability = ModelAvailabilityEvaluator.EvaluateAvailability(
            new AIOptions(),
            LocalRuntimeSnapshot.Empty,
            readiness);

        var catalog = ChatWorkspaceDomain.BuildModelCatalog(settings: null, [.. KnownModels.All], availability);

        foreach (var id in ExpectedAntigravityIds)
        {
            var option = Assert.Single(catalog.Options, m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));
            Assert.True(option.Ready, $"Expected {id} to be Ready=true in ChatWorkspace catalog.");
            Assert.False(option.IsLocal);
            Assert.Equal("Antigravity", option.Provider);
        }
    }
}
