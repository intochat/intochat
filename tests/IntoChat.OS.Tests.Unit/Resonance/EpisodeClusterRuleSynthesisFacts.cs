using System.Security.Cryptography;
using DigitalBrain;
using DigitalBrain.State;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Resonance;

public sealed class EpisodeClusterRuleSynthesisFacts
{
    private static readonly BrainId Brain = new("brain-m02-synthesis");

    private sealed class TestCasStore : IBrainCasStore
    {
        private readonly Dictionary<string, byte[]> _blobs = new(StringComparer.Ordinal);
        public ValueTask<string> PutContentAsync(BrainId brain, ReadOnlyMemory<byte> content, CancellationToken ct = default)
        {
            var sha = Convert.ToHexStringLower(SHA256.HashData(content.Span));
            _blobs[sha] = content.ToArray();
            return ValueTask.FromResult(sha);
        }
        public ValueTask<byte[]?> GetContentAsync(BrainId brain, string sha256Hex, CancellationToken ct = default) => ValueTask.FromResult(_blobs.GetValueOrDefault(sha256Hex));
        public ValueTask<bool> HasShardAsync(string shardCid, CancellationToken ct = default) => ValueTask.FromResult(_blobs.ContainsKey(shardCid));
        public ValueTask PutShardAsync(string shardCid, ReadOnlyMemory<byte> sealedBytes, CancellationToken ct = default) { _blobs[shardCid] = sealedBytes.ToArray(); return ValueTask.CompletedTask; }
        public ValueTask<byte[]?> GetShardAsync(string shardCid, CancellationToken ct = default) => ValueTask.FromResult(_blobs.GetValueOrDefault(shardCid));
    }

    [Fact]
    public async Task SleepConsolidation_PromotesRule_HitsFastPath_RejectsAll32Foils_AndRollsBack()
    {
        var coordinator = new BrainResonanceCoordinator(casStore: new TestCasStore());
        var baseline = await coordinator.RunSleepConsolidationAsync(Brain, minClusterEpisodes: 3, ct: TestContext.Current.CancellationToken);
        var parentCid = baseline.CommitCid!;
        await SeedClusterAsync(coordinator);

        var report = await coordinator.RunSleepConsolidationAsync(Brain, minClusterEpisodes: 3, ct: TestContext.Current.CancellationToken);
        Assert.Equal(1, report.PromotedExecutableRules);
        Assert.Equal(0, report.RejectedCandidateRules);

        await AssertFastPathHitAsync(coordinator);
        await AssertAllFoilsMissAsync(coordinator);

        Assert.True(await coordinator.RollbackConsciousnessCommitAsync(Brain, parentCid, ct: TestContext.Current.CancellationToken));
        var scorecard = coordinator.GetReadinessScorecard(Brain);
        Assert.Equal(0, scorecard.PromotedRuleCount);
    }

    [Fact]
    public async Task SynthesizeCandidates_IgnoresEpisodesWithNullToolCallsOrBlankToolNames()
    {
        var mind = new BrainMindAggregate(new BrainId("brain-m02b-null-guard"));
        var embedding = HybridMemoryEmbedder.LocalDeterministicEmbed("legacy wal episode probe");
        mind.Episodes.Add(new CognitiveEpisodeTrace("ep-null", "legacy wal episode probe", "ok", null!, ["knot:root"], embedding, DateTimeOffset.UtcNow));
        mind.Episodes.Add(new CognitiveEpisodeTrace("ep-blank", "legacy wal episode probe", "ok", [("", "{}", "{}"), (null!, "{}", "{}")], ["knot:root"], embedding, DateTimeOffset.UtcNow));

        var candidates = EpisodeClusterRuleSynthesizer.SynthesizeCandidates(mind, minClusterEpisodes: 2);
        Assert.Empty(candidates);
        await Task.CompletedTask;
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

        for (var i = 0; i < utterances.Length; i++)
        {
            var utterance = utterances[i];
            var embedding = HybridMemoryEmbedder.LocalDeterministicEmbed(utterance);
            await coordinator.RecordSystemTwoEpisodeAsync(Brain, $"run-{i}", utterance, "Devcontainer pool is connected.", calls, embedding, ct: TestContext.Current.CancellationToken);
        }
    }

    private static async Task AssertFastPathHitAsync(BrainResonanceCoordinator coordinator)
    {
        const string probe = "check aspire devcontainer pool status";
        var embedding = HybridMemoryEmbedder.LocalDeterministicEmbed(probe);
        var resolution = await coordinator.TryResolveSystemOneTurnAsync(Brain, probe, [embedding], ct: TestContext.Current.CancellationToken);

        Assert.True(resolution.HitFastPath);
        Assert.Contains(resolution.PlannedCalls, call => call.ToolOrContractName == "devcontainer_status");
        Assert.Equal(1, coordinator.GetReadinessScorecard(Brain).System1FastPathHits);
    }

    private static async Task AssertAllFoilsMissAsync(BrainResonanceCoordinator coordinator)
    {
        Assert.Equal(32, EpisodeClusterRuleSynthesizer.DefaultCounterfactualFoils.Length);
        foreach (var foil in EpisodeClusterRuleSynthesizer.DefaultCounterfactualFoils)
        {
            var embedding = HybridMemoryEmbedder.LocalDeterministicEmbed(foil);
            var resolution = await coordinator.TryResolveSystemOneTurnAsync(Brain, foil, [embedding], ct: TestContext.Current.CancellationToken);
            Assert.False(resolution.HitFastPath);
        }
    }
}
