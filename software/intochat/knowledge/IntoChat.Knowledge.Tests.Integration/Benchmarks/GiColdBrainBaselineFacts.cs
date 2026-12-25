using System.Text.Json;
using IntoChat.Knowledge;
using IntoChat.Knowledge.Contracts;
using IntoChat.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.Knowledge.Tests.Integration.Benchmarks;

public sealed class GiColdBrainBaselineFacts
{
    [Fact]
    public async Task ColdBrainBaselineEpochE0ProducesValidScorecardAndAotJsonRoundTrip()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var testHarness = await SoftwareTestHarness<KnowledgeSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            ct: ct);

        var services = new ServiceCollection();
        KnowledgeSoftware.ConfigureServices(services, new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();

        var arenaHost = provider.GetRequiredService<KnowledgeArenaHost>();
        var benchmark = new GiBenchmarkHarness(arenaHost, TimeProvider.System);

        var snapshot = await benchmark.RunEpochAsync(testHarness.Brain.Id, "E_0", ct);

        Assert.Equal("E_0", snapshot.EpochId);
        Assert.InRange(snapshot.CompositeGiIqScore, 0.0, 100.0);
        Assert.InRange(snapshot.Score, 0, 100);
        Assert.True(snapshot.KnotCount >= 0);
        Assert.Equal(0, snapshot.PromotedRuleCount);
        Assert.Single(snapshot.History);

        var json = JsonSerializer.Serialize(snapshot, KnowledgeContractsJsonContext.Default.GiScorecardSnapshot);
        Assert.Contains("\"score\"", json, StringComparison.Ordinal);
        Assert.Contains("\"knotCount\"", json, StringComparison.Ordinal);

        var roundTripped = JsonSerializer.Deserialize(json, KnowledgeContractsJsonContext.Default.GiScorecardSnapshot);
        Assert.NotNull(roundTripped);
        Assert.Equal(snapshot.EpochId, roundTripped.EpochId);
        Assert.Equal(snapshot.Score, roundTripped.Score);
        Assert.Equal(snapshot.KnotCount, roundTripped.KnotCount);
    }
}
