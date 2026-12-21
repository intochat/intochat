using DigitalBrain.Plasticity;
using DigitalBrain.Specifications;
using DigitalBrain.Synapses;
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
        var vetoedId = new NeuronId(host.Brain.Id, new NeuronType("worker"), new NeuronKey("vetoed"));
        var subId = new NeuronId(host.Brain.Id, new NeuronType("worker"), new NeuronKey("sub"));
        var vetoSyn = new SynapseId("syn-vetoed");
        var subSyn = new SynapseId("syn-sub");

        await host.Brain.MountAsync(new DelegateNeuron(vetoedId, _ => [new PongSignal("v")]), ct);
        await host.Brain.MountAsync(new DelegateNeuron(subId, _ => [new PongSignal("s")], threshold: new ActivationThreshold(0.95f)), ct);
        await host.Brain.ConnectAsync(new PlasticWeightedSynapse(vetoSyn, NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(vetoedId), 0.7f), ct);
        await host.Brain.ConnectAsync(new VetoSynapse(new SynapseId("v-guard"), NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(vetoedId), SignalSpecifications.Any(), "vetoed"), ct);
        await host.Brain.ConnectAsync(new PlasticWeightedSynapse(subSyn, NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(subId), 0.2f), ct);

        var wave = await host.StimulateAndRecordAsync(new PingSignal("probe"), ct: ct);
        await host.Brain.FeedbackAsync(wave[0].TraceId, OutcomeValence.Positive, ct);

        Assert.All(host.Brain.GetSynapses().OfType<IWeightedSynapse>(), s => Assert.False(s.Weight.HasLearnedDelta));
        host.AssertSynapseEffectiveWeight(vetoSyn, 0.7f);
        host.AssertSynapseEffectiveWeight(subSyn, 0.2f);
    }

    [Fact]
    public async Task PositiveAndNegativeValenceStrengthenAndInhibitActivatedSynapse()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = TestBrainHost.Create("valence-brain");
        var targetId = new NeuronId(host.Brain.Id, new NeuronType("worker"), new NeuronKey("t1"));
        var synId = new SynapseId("syn-plastic");

        await host.Brain.MountAsync(new DelegateNeuron(targetId, _ => [new PongSignal("ok")]), ct);
        await host.Brain.ConnectAsync(new PlasticWeightedSynapse(synId, NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(targetId), 0.5f), ct);

        var wave1 = await host.StimulateAndRecordAsync(new PingSignal("good"), ct: ct);
        await host.Brain.FeedbackAsync(wave1[0].TraceId, OutcomeValence.Positive, ct);
        var afterPositive = host.GetSynapseEffectiveWeight(synId);
        Assert.True(afterPositive > 0.5f);

        var wave2 = await host.StimulateAndRecordAsync(new PingSignal("bad"), ct: ct);
        await host.Brain.FeedbackAsync(wave2[0].TraceId, OutcomeValence.Negative, ct);
        var afterNegative = host.GetSynapseEffectiveWeight(synId);
        Assert.True(afterNegative < afterPositive);
    }

    [Fact]
    public void PlasticSynapseWeightUpdatesInPlaceWithoutRebuildingTopologyIndex()
    {
        var graph = new InMemorySynapseGraph();
        var brainId = new BrainId("o1-plasticity-brain");
        var targetId = new NeuronId(brainId, new NeuronType("worker"), new NeuronKey("t1"));
        var synId = new SynapseId("syn-o1");

        graph.RegisterNeuron(new NeuronDescriptor(targetId, new ActivationThreshold(0.25f)));
        graph.Connect(new PlasticWeightedSynapse(synId, NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(targetId), 0.5f));

        _ = graph.ResolveOutgoingRoutes(null);
        Assert.Equal(1, graph.IndexRebuildCount);

        var changed = graph.TryTransformSynapse(
            synId,
            current => ((IPlasticSynapse)current).Reinforce(OutcomeValence.Positive, 1.0f, 0.2f));
        Assert.True(changed);
        Assert.Equal(1, graph.IndexRebuildCount);

        Assert.True(graph.TryGetSynapse(synId, out var updated));
        var plastic = Assert.IsType<PlasticWeightedSynapse>(updated);
        Assert.True(plastic.Weight.EffectiveWeight > 0.5f);
        Assert.True(plastic.Weight.HasLearnedDelta);
    }

    [Fact]
    public void SignalBaseRecordHasZeroDeclaredProperties()
    {
        var declaredProps = typeof(Signal).GetProperties(
            System.Reflection.BindingFlags.DeclaredOnly | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
        Assert.Empty(declaredProps);
    }
}
