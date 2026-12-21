using System.Runtime.CompilerServices;
using DigitalBrain.Runtime.Orleans.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Hosting;
using Orleans.TestingHost;
using Xunit;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration;

public sealed class MultiSiloConfigurator : ISiloConfigurator
{
    public void Configure(ISiloBuilder siloBuilder)
    {
        _ = siloBuilder
            .UseDigitalBrainOrleans(
                configureRegistry: registry =>
                {
                    _ = registry
                        .RegisterSignal<IntegrationAskSignal>("test.int.ask@1", IntegrationTestSignalJsonContext.Default)
                        .RegisterSignal<IntegrationReplySignal>("test.int.reply@1", IntegrationTestSignalJsonContext.Default);
                })
            .AddDigitalBrainNeuron("echo", static (_, id) => new CatalogEchoNeuron(id));
    }

    internal sealed class CatalogEchoNeuron(NeuronId id) : NeuronBase(id)
    {
        public override async IAsyncEnumerable<Signal> ReactAsync(
            IReadOnlyList<SignalEnvelope> stimuli,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            foreach (var stimulus in stimuli)
            {
                yield return new IntegrationReplySignal($"{((IntegrationAskSignal)stimulus.Payload).Text}->distributed");
            }
        }
    }
}

public sealed class MultiSiloOrleansTests
{
    [Fact]
    public async Task TwoSiloCluster_ActivatesCatalogRegisteredNeuronsAcrossSilos()
    {
        var ct = TestContext.Current.CancellationToken;
        var builder = new TestClusterBuilder(2);
        _ = builder.AddSiloBuilderConfigurator<MultiSiloConfigurator>();
        await using var cluster = builder.Build();
        await cluster.DeployAsync(ct);
        try
        {
            var services = ((InProcessSiloHandle)cluster.Primary!).SiloHost.Services;
            var factory = services.GetRequiredService<OrleansBrainFactory>();
            for (var i = 0; i < 6; i++)
            {
                var brainId = new BrainId($"multi-silo-brain-{i}-{Guid.NewGuid():N}");
                await using var brain = factory.CreateBrain(brainId);
                var echoId = new NeuronId(brainId, "echo", "e1");
                await brain.MountAsync(new MultiSiloConfigurator.CatalogEchoNeuron(echoId), ct);
                await brain.ConnectAsync(
                    new Synapse(new SynapseId($"s-{i}"), NeuronTarget.All, NeuronTarget.Of(echoId), 0.9f, signalType: SignalTypes.Of<IntegrationAskSignal>()),
                    ct);

                var reply = await brain.AskAsync<IntegrationReplySignal>(new IntegrationAskSignal($"msg-{i}"), ct: ct);
                Assert.Equal($"msg-{i}->distributed", reply.Text);
            }
        }
        finally { await cluster.StopAllSilosAsync(ct); }
    }

}
