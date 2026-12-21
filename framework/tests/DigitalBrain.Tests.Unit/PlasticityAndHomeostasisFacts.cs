using DigitalBrain.Configuration;
using DigitalBrain.Plasticity;
using DigitalBrain.Specifications;
using DigitalBrain.Synapses;
using DigitalBrain.Testing;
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

        Assert.Empty(host.Brain.GetLearnedDeltas());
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
    public async Task RowExcitatoryBudgetNormalizesPositiveWeightsWithoutWeakeningInhibitory()
    {
        var ct = TestContext.Current.CancellationToken;
        var config = new BrainConfig(plasticity: new BrainPlasticityConfig(LearningRate: 0.5f, RowExcitatoryBudget: 1.0f));
        await using var host = TestBrainHost.Create("homeostasis-brain", config);
        var srcId = new NeuronId(host.Brain.Id, new NeuronType("src"), new NeuronKey("s1"));
        var t1Id = new NeuronId(host.Brain.Id, new NeuronType("dst"), new NeuronKey("d1"));
        var t2Id = new NeuronId(host.Brain.Id, new NeuronType("dst"), new NeuronKey("d2"));
        var inhId = new NeuronId(host.Brain.Id, new NeuronType("dst"), new NeuronKey("inh"));
        await host.Brain.MountAsync(new DelegateNeuron(srcId, _ => [new PongSignal("from-src")]), ct);
        await host.Brain.MountAsync(new DelegateNeuron(t1Id, _ => []), ct);
        await host.Brain.MountAsync(new DelegateNeuron(t2Id, _ => []), ct);
        await host.Brain.MountAsync(new DelegateNeuron(inhId, _ => []), ct);
        var (s1, s2, sInh) = (new SynapseId("exc-1"), new SynapseId("exc-2"), new SynapseId("inh-1"));
        await host.Brain.ConnectAsync(new WeightedSynapse(new SynapseId("in"), NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(srcId), 0.9f), ct);
        await host.Brain.ConnectAsync(new PlasticWeightedSynapse(s1, NeuronSpecifications.ForNeuron(srcId), NeuronSpecifications.ForNeuron(t1Id), 0.7f), ct);
        await host.Brain.ConnectAsync(new PlasticWeightedSynapse(s2, NeuronSpecifications.ForNeuron(srcId), NeuronSpecifications.ForNeuron(t2Id), 0.7f), ct);
        await host.Brain.ConnectAsync(new PlasticWeightedSynapse(sInh, NeuronSpecifications.ForNeuron(srcId), NeuronSpecifications.ForNeuron(inhId), -0.6f), ct);

        var wave = await host.StimulateAndRecordAsync(new PingSignal("fire"), ct: ct);
        await host.Brain.FeedbackAsync(wave[0].TraceId, OutcomeValence.Positive, ct);

        var positiveSum = host.GetSynapseEffectiveWeight(s1) + host.GetSynapseEffectiveWeight(s2);
        Assert.InRange(positiveSum, 0.99f, 1.01f);
        host.AssertSynapseEffectiveWeight(sInh, -0.6f);
    }
}
