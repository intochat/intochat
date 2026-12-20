using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Resonance;

public sealed class EpisodeClusterRuleSynthesisFacts
{
    private const string BrainId = "brain-m02-synthesis";

    [Fact]
    public async Task SleepConsolidation_PromotesRule_HitsFastPath_RejectsAll32Foils_AndRollsBack()
    {
        var coordinator = new BrainResonanceCoordinator();
        var parentCid = coordinator.GetHeadCommitId(BrainId);
        await SeedClusterAsync(coordinator);

        var report = await coordinator.RunSleepConsolidationAsync(BrainId, minClusterEpisodes: 3);
        Assert.Equal(1, report.PromotedRuleCount);
        Assert.Equal(0, report.RejectedRuleCount);

        await AssertFastPathHitAsync(coordinator);
        await AssertAllFoilsMissAsync(coordinator);

        await coordinator.RollbackConsciousnessCommitAsync(BrainId, parentCid);
        var scorecard = coordinator.GetReadinessScorecard(BrainId);
        Assert.Equal(0, scorecard.PromotedRuleCount);
    }

    private static async Task SeedClusterAsync(BrainResonanceCoordinator coordinator)
    {
        string[] utterances =
        [
            "check aspire devcontainer pool status",
            "please check devcontainer pool status in aspire",
            "show aspire devcontainer pool status"
        ];
        (string ToolName, string ArgumentsJson, string ResultJson)[] calls =
        [
            ("devcontainer_status", "{}", "{\"connected\":true}")
        ];

        foreach (var utterance in utterances)
        {
            var embedding = HybridMemoryEmbedder.LocalDeterministicEmbed(utterance);
            await coordinator.RecordEpisodeAsync(BrainId, utterance, calls, embedding);
        }
    }

    private static async Task AssertFastPathHitAsync(BrainResonanceCoordinator coordinator)
    {
        const string probe = "check aspire devcontainer pool status";
        var embedding = HybridMemoryEmbedder.LocalDeterministicEmbed(probe);
        var resolution = await coordinator.TryResolveSystemOneTurnAsync(BrainId, probe, [embedding]);

        Assert.True(resolution.HitFastPath);
        Assert.Contains(resolution.PlannedCalls, call => call.ToolName == "devcontainer_status");
        Assert.Equal(1, coordinator.GetReadinessScorecard(BrainId).System1FastPathHits);
    }

    private static async Task AssertAllFoilsMissAsync(BrainResonanceCoordinator coordinator)
    {
        Assert.Equal(32, EpisodeClusterRuleSynthesizer.DefaultCounterfactualFoils.Length);
        foreach (var foil in EpisodeClusterRuleSynthesizer.DefaultCounterfactualFoils)
        {
            var embedding = HybridMemoryEmbedder.LocalDeterministicEmbed(foil);
            var resolution = await coordinator.TryResolveSystemOneTurnAsync(BrainId, foil, [embedding]);
            Assert.False(resolution.HitFastPath);
        }
    }
}
