using DigitalBrain.Testing;
using DigitalBrain.Topology;
using Xunit;

namespace DigitalBrain.Tests.Unit;

public sealed class PlasticityAndHomeostasisFacts
{
    private sealed record BlockSynapse(string Id, NeuronTarget Source, NeuronTarget Target) : ISynapse
    {
        public SynapseEffect Evaluate(in SynapseContext context) => SynapseEffect.Block;
    }

    [Fact]
    public async Task VetoedAndSubThresholdNeuronsRecordZeroEligibilityTraces()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = TestBrainHost.Create("zero-trace-brain");
        var vetoedId = new NeuronId(host.Brain.Id, "worker", "vetoed");
        var subId = new NeuronId(host.Brain.Id, "worker", "sub");
        const string vetoSyn = "syn-vetoed";
        const string subSyn = "syn-sub";

        await host.Brain.MountAsync(new DelegateNeuron(vetoedId, _ => [new PongSignal("v")]), ct);
        await host.Brain.MountAsync(new DelegateNeuron(subId, _ => [new PongSignal("s")], threshold: 0.95f), ct);
        await host.Brain.ConnectAsync(new Synapse(vetoSyn, NeuronTarget.All, NeuronTarget.Of(vetoedId), 0.7f, canLearn: true), ct);
        await host.Brain.ConnectAsync(new BlockSynapse("v-guard", NeuronTarget.All, NeuronTarget.Of(vetoedId)), ct);
        await host.Brain.ConnectAsync(new Synapse(subSyn, NeuronTarget.All, NeuronTarget.Of(subId), 0.2f, canLearn: true), ct);

        var wave = await host.StimulateAndRecordAsync(new PingSignal("probe"), ct: ct);
        await host.Brain.LearnAsync(wave[0].TraceId, 1f, ct);

        Assert.All((await host.Brain.GetSynapsesAsync(ct)).OfType<Synapse>(), s => Assert.Equal(0f, s.LearnedDelta));
        await host.AssertSynapseEffectiveWeightAsync(vetoSyn, 0.7f, ct: ct);
        await host.AssertSynapseEffectiveWeightAsync(subSyn, 0.2f, ct: ct);
    }

    [Fact]
    public async Task PositiveAndNegativeValenceStrengthenAndInhibitActivatedSynapse()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = TestBrainHost.Create("valence-brain");
        var targetId = new NeuronId(host.Brain.Id, "worker", "t1");
        const string synId = "syn-plastic";

        await host.Brain.MountAsync(new DelegateNeuron(targetId, _ => [new PongSignal("ok")]), ct);
        await host.Brain.ConnectAsync(new Synapse(synId, NeuronTarget.All, NeuronTarget.Of(targetId), 0.5f, canLearn: true), ct);

        var wave1 = await host.StimulateAndRecordAsync(new PingSignal("good"), ct: ct);
        await host.Brain.LearnAsync(wave1[0].TraceId, 1f, ct);
        await host.Brain.AssertLearnedDeltaPositiveAsync(synId, ct);
        var afterPositive = await host.GetSynapseEffectiveWeightAsync(synId, ct);
        Assert.True(afterPositive > 0.5f);

        var wave2 = await host.StimulateAndRecordAsync(new PingSignal("bad"), ct: ct);
        await host.Brain.LearnAsync(wave2[0].TraceId, -1f, ct);
        var afterNegative = await host.GetSynapseEffectiveWeightAsync(synId, ct);
        Assert.True(afterNegative < afterPositive);
    }

    [Fact]
    public async Task PlasticSynapseWeightUpdatesCleanlyThroughSetAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var graph = new InMemorySynapseGraph();
        var brainId = new BrainId("plasticity-set-brain");
        var targetId = new NeuronId(brainId, "worker", "t1");
        const string synId = "syn-set";
        var initial = new Synapse(synId, NeuronTarget.All, NeuronTarget.Of(targetId), 0.5f, canLearn: true);

        graph.RegisterNeuron(new NeuronDescriptor(targetId, 0.25f));
        await graph.ConnectAsync(initial, ct);
        await graph.SetAsync(initial.Adapt(1f, 1f, 0.2f), ct);

        Assert.True(graph.TryGetSynapse(synId, out var updated));
        var plastic = Assert.IsType<Synapse>(updated);
        Assert.True(plastic.EffectiveWeight > 0.5f);
        Assert.True(plastic.LearnedDelta > 0f);
    }
}
