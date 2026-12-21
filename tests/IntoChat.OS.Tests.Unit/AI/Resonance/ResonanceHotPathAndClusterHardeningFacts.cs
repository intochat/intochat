using DigitalBrain;
using DigitalBrain.Graph;
using IntoChat.Aspire.Screens;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Kernel.AspireServer;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using Microsoft.Extensions.Configuration;
using Orleans.Configuration;
using Xunit;

namespace IntoChat.OS.Tests.Unit.AI.Resonance;

public sealed class ResonanceHotPathAndClusterHardeningFacts
{
    [Fact]
    public async Task ResolveSystemOneAsync_caps_stalled_embedder_at_500ms_and_falls_back_deterministically()
    {
        var coordinator = new BrainResonanceCoordinator();
        var brain = new BrainId("test-p1-hotpath");
        var arena = coordinator.ArenaFor(brain);
        arena.RegisterRuleNode(
            new RuleExpression("rule:p1-seed", "return Abstain();", Seed: 1, ContextBindings: new Dictionary<string, string>(), Score: 0.9f, HierarchyLevel: 1),
            ["concept:unrelated-anchor"]);
        arena.EnsureNode("concept:p1-seed");
        var host = coordinator.HostFor(brain);
        var stalledEmbedder = new StalledMemoryEmbedder();
        var ctxRay = new ContextKnot("ctx:p1", 1_700_000_000_000, "chat", "conversations/main");

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var resolution = await ResonanceTurnPipeline.ResolveSystemOneAsync(
            host,
            brain,
            "zxqvbnm_unmatched_token_98765",
            ctxRay,
            extraSeeds: [("concept:p1-seed", 0.50f)],
            stalledEmbedder,
            vectorStore: null,
            CancellationToken.None);
        sw.Stop();

        Assert.NotNull(resolution);
        Assert.False(resolution.Decision.HitFastPath);
        Assert.DoesNotContain("[GI Meter:", resolution.InstructionsBlock);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"Expected < 2s but elapsed {sw.Elapsed}");
        Assert.True(stalledEmbedder.WasCanceled);
    }

    [Fact]
    public void ResolveConfiguredReplicaCount_respects_replica_count_and_csv_replicas()
    {
        var empty = new ConfigurationBuilder().Build();
        Assert.Equal(1, ServerHostingExtensions.ResolveConfiguredReplicaCount(empty));

        var twoCsv = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["IntoChatOS:Kernel:Replicas"] = "os-a,os-b",
            })
            .Build();
        Assert.Equal(2, ServerHostingExtensions.ResolveConfiguredReplicaCount(twoCsv));

        var explicitCount = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["IntoChatOS:Kernel:ReplicaCount"] = "3",
            })
            .Build();
        Assert.Equal(3, ServerHostingExtensions.ResolveConfiguredReplicaCount(explicitCount));
    }

    [Fact]
    public void ConfigureSingleSiloMembership_only_applies_aggressive_single_silo_probe_when_single_silo()
    {
        var multiSilo = new ClusterMembershipOptions();
        ServerHostingExtensions.ConfigureSingleSiloMembership(multiSilo, isDevelopment: true, isLocalhostSingleSilo: false);
        Assert.NotEqual(TimeSpan.FromMilliseconds(250), multiSilo.ProbeTimeout);
        Assert.NotEqual(1, multiSilo.NumVotesForDeathDeclaration);

        var singleSilo = new ClusterMembershipOptions();
        ServerHostingExtensions.ConfigureSingleSiloMembership(singleSilo, isDevelopment: true, isLocalhostSingleSilo: true);
        Assert.Equal(TimeSpan.FromMilliseconds(250), singleSilo.ProbeTimeout);
        Assert.Equal(1, singleSilo.NumVotesForDeathDeclaration);
    }

    [Fact]
    public void AspireApp_ResolveDefaultRollKernelTarget_does_not_hardcode_os_b_for_single_silo()
    {
        var single = new AspireObservatorySnapshot
        {
            ActiveReplica = "os-a",
            ReplicaStatus = "os-a:ready",
        };
        Assert.Equal("os-a", AspireApp.ResolveDefaultRollKernelTarget(single));

        var dual = new AspireObservatorySnapshot
        {
            ActiveReplica = "os-a",
            ReplicaStatus = "os-a:ready,os-b:ready",
        };
        Assert.Equal("os-b", AspireApp.ResolveDefaultRollKernelTarget(dual));
    }

    private sealed class StalledMemoryEmbedder : IMemoryEmbedder
    {
        public bool WasCanceled { get; private set; }

        public Task<float[]> EmbedAsync(string text, CancellationToken ct = default)
            => Task.FromResult(HybridMemoryEmbedder.LocalDeterministicEmbed(text));

        public async Task<IReadOnlyList<(string ModelId, float[] Vector, float Weight)>> EmbedParallelCompassesAsync(string text, CancellationToken ct = default)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(10), ct);
                return [];
            }
            catch (OperationCanceledException)
            {
                WasCanceled = true;
                throw;
            }
        }
    }
}
