using DigitalBrain.Testing;
using DigitalBrain.Topology;
using Xunit;

namespace DigitalBrain.Tests.Unit;

public sealed class PlasticityAndHomeostasisFacts
{
    [Fact]
    public async Task VetoedAndSubThresholdNeuronsRecordZeroEligibilityTraces()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = TestBrainHost.Create("zero-trace-brain");
        var vetoedId = new NeuronId(host.Brain.Id, "worker", "vetoed");
        var subId = new NeuronId(host.Brain.Id, "worker", "sub");
        var vetoSyn = new SynapseId("syn-vetoed");
        var subSyn = new SynapseId("syn-sub");

        await host.Brain.MountAsync(new DelegateNeuron(vetoedId, _ => [new PongSignal("v")]), ct);
        await host.Brain.MountAsync(new DelegateNeuron(subId, _ => [new PongSignal("s")], threshold: 0.95f), ct);
        await host.Brain.ConnectAsync(new Synapse(vetoSyn, NeuronSelector.Any, NeuronSelector.For(vetoedId), 0.7f, plastic: true), ct);
        await host.Brain.ConnectAsync(new VetoSynapse(new SynapseId("v-guard"), NeuronSelector.Any, NeuronSelector.For(vetoedId)), ct);
        await host.Brain.ConnectAsync(new Synapse(subSyn, NeuronSelector.Any, NeuronSelector.For(subId), 0.2f, plastic: true), ct);

        var wave = await host.StimulateAndRecordAsync(new PingSignal("probe"), ct: ct);
        await host.Brain.FeedbackAsync(wave[0].TraceId, 1f, ct);

        Assert.All(host.Brain.GetSynapses().OfType<Synapse>(), s => Assert.Equal(0f, s.LearnedDelta));
        host.AssertSynapseEffectiveWeight(vetoSyn, 0.7f);
        host.AssertSynapseEffectiveWeight(subSyn, 0.2f);
    }

    [Fact]
    public async Task PositiveAndNegativeValenceStrengthenAndInhibitActivatedSynapse()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = TestBrainHost.Create("valence-brain");
        var targetId = new NeuronId(host.Brain.Id, "worker", "t1");
        var synId = new SynapseId("syn-plastic");

        await host.Brain.MountAsync(new DelegateNeuron(targetId, _ => [new PongSignal("ok")]), ct);
        await host.Brain.ConnectAsync(new Synapse(synId, NeuronSelector.Any, NeuronSelector.For(targetId), 0.5f, plastic: true), ct);

        var wave1 = await host.StimulateAndRecordAsync(new PingSignal("good"), ct: ct);
        await host.Brain.FeedbackAsync(wave1[0].TraceId, 1f, ct);
        var afterPositive = host.GetSynapseEffectiveWeight(synId);
        Assert.True(afterPositive > 0.5f);

        var wave2 = await host.StimulateAndRecordAsync(new PingSignal("bad"), ct: ct);
        await host.Brain.FeedbackAsync(wave2[0].TraceId, -1f, ct);
        var afterNegative = host.GetSynapseEffectiveWeight(synId);
        Assert.True(afterNegative < afterPositive);
    }

    [Fact]
    public async Task PlasticSynapseWeightUpdatesInPlaceWithoutRebuildingTopologyIndex()
    {
        var ct = TestContext.Current.CancellationToken;
        var graph = new InMemorySynapseGraph();
        var brainId = new BrainId("o1-plasticity-brain");
        var targetId = new NeuronId(brainId, "worker", "t1");
        var synId = new SynapseId("syn-o1");

        graph.RegisterNeuron(new NeuronDescriptor(targetId, 0.25f));
        await graph.ConnectAsync(new Synapse(synId, NeuronSelector.Any, NeuronSelector.For(targetId), 0.5f, plastic: true), ct);

        _ = graph.ResolveOutgoingRoutes(null);
        Assert.Equal(1, graph.IndexRebuildCount);

        var changed = await graph.TryTransformSynapseAsync(
            synId,
            current => current.Reinforce(1f, 1f, 0.2f),
            ct);
        Assert.True(changed);
        Assert.Equal(1, graph.IndexRebuildCount);

        Assert.True(graph.TryGetSynapse(synId, out var updated));
        var plastic = Assert.IsType<Synapse>(updated);
        Assert.True(plastic.EffectiveWeight > 0.5f);
        Assert.True(plastic.LearnedDelta > 0f);
    }
}
