using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using DigitalBrain.Engine.Synapses;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Neurons;
using DigitalBrain.Runtime.Orleans.Placement;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Hosting;
using Orleans.Runtime;
using Orleans.TestingHost;
using Xunit;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration;

public sealed class MultiSiloConfigurator : ISiloConfigurator
{
    public void Configure(ISiloBuilder siloBuilder)
    {
        _ = siloBuilder
            .UseDigitalBrainOrleans(
                configureRegistry: static registry =>
                {
                    _ = registry
                        .AddResolver(IntegrationTestSignalJsonContext.Default)
                        .RegisterSignal<IntegrationAskSignal>()
                        .RegisterSignal<IntegrationReplySignal>();
                })
            .AddDigitalBrainNeuron("echo", static (sp, id) =>
                new CatalogEchoNeuron(id, sp.GetRequiredService<ILocalSiloDetails>().SiloAddress.ToParsableString()))
            .ConfigureServices(static services => services.AddSingleton(new ConcurrentQueue<string>()));
    }

    private sealed class CatalogEchoNeuron(NeuronId id, string siloAddress) : NeuronBase(id)
    {
        public override async IAsyncEnumerable<Signal> ProcessAsync(
            ReadOnlyMemory<Signal> signals,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            for (var i = 0; i < signals.Length; i++)
            {
                yield return new IntegrationReplySignal($"{((IntegrationAskSignal)signals.Span[i]).Text}@{siloAddress}");
            }
        }
    }
}

public sealed class MultiSiloOrleansTests
{
    [Fact]
    public async Task TwoSiloCluster_ActivatesFactoryRegisteredNeuronsAcrossBothSilosWithoutClientInstanceCheat()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var cluster = await DeployTwoSiloClusterAsync(ct);
        try
        {
            var services = ((InProcessSiloHandle)cluster.Primary!).SiloHost.Services;
            var factory = services.GetRequiredService<OrleansBrainFactory>();
            var hostingSilos = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < 12; i++)
            {
                var brainId = new BrainId($"multi-silo-brain-{i}-{Guid.NewGuid():N}");
                await using var brain = factory.CreateBrain(brainId);
                var echoId = new NeuronId(brainId, "echo", "e1");
                await brain.MountAsync(new ThrowingStubNeuron(echoId), ct);
                await brain.ConnectAsync(new WeightedSynapse(new SynapseId($"s-{i}"), NeuronTarget.All, NeuronTarget.Of(echoId), 0.9f, signalType: SignalTypes.Of<IntegrationAskSignal>()), ct);

                var reply = await brain.AskAsync<IntegrationReplySignal>(new IntegrationAskSignal($"msg-{i}"), ct);
                var parts = reply.Signal.Text.Split('@', 2);
                Assert.Equal($"msg-{i}", parts[0]);
                _ = hostingSilos.Add(parts[1]);
            }

            Assert.True(hostingSilos.Count >= 2);
            Assert.All(cluster.Silos, static s => Assert.Empty(((InProcessSiloHandle)s).SiloHost.Services.GetRequiredService<OrleansNeuronRegistry>().GetRegisteredIds()));
        }
        finally { await cluster.StopAllSilosAsync(ct); }
    }

    [Fact]
    public async Task MountAsync_RollsBackAdHocInstanceWhenPlacedOnMismatchedSilo()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var cluster = await DeployTwoSiloClusterAsync(ct);
        try
        {
            var primary = (InProcessSiloHandle)cluster.Primary!;
            var secondary = (InProcessSiloHandle)cluster.Silos.First(s => !s.SiloAddress.Equals(primary.SiloAddress));
            var remoteBrainId = FindBrainPlacedOnOtherSilo(primary.SiloAddress, secondary.SiloAddress);
            var factory = primary.SiloHost.Services.GetRequiredService<OrleansBrainFactory>();
            await using var brain = factory.CreateBrain(remoteBrainId);
            var adhocId = new NeuronId(remoteBrainId, "adhoc", "n1");

            _ = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await brain.MountAsync(new ThrowingStubNeuron(adhocId), ct));

            Assert.DoesNotContain(adhocId, primary.SiloHost.Services.GetRequiredService<OrleansNeuronRegistry>().GetRegisteredIds());
            Assert.DoesNotContain(adhocId, secondary.SiloHost.Services.GetRequiredService<OrleansNeuronRegistry>().GetRegisteredIds());
        }
        finally { await cluster.StopAllSilosAsync(ct); }
    }

    private static async Task<TestCluster> DeployTwoSiloClusterAsync(CancellationToken ct)
    {
        var builder = new TestClusterBuilder(2);
        _ = builder.AddSiloBuilderConfigurator<MultiSiloConfigurator>();
        var cluster = builder.Build();
        await cluster.DeployAsync(ct);
        return cluster;
    }

    private static BrainId FindBrainPlacedOnOtherSilo(SiloAddress local, SiloAddress remote)
    {
        var localKey = local.ToParsableString();
        var remoteKey = remote.ToParsableString();
        for (var i = 0; i < 128; i++)
        {
            var candidate = $"mismatch-brain-{i}";
            if (BrainAffinePlacementDirector.ComputeWeight(candidate, remoteKey)
                > BrainAffinePlacementDirector.ComputeWeight(candidate, localKey))
            {
                return new BrainId(candidate);
            }
        }

        throw new InvalidOperationException("Failed to locate a BrainId placed on remote silo.");
    }

    private sealed class ThrowingStubNeuron(NeuronId id) : NeuronBase(id)
    {
        public override IAsyncEnumerable<Signal> ProcessAsync(ReadOnlyMemory<Signal> signals, CancellationToken ct = default)
            => throw new InvalidOperationException("Caller stub must never be invoked.");
    }
}
