using DigitalBrain.Engine;
using DigitalBrain.Engine.Synapses;
using DigitalBrain.Engine.Thinking;
using DigitalBrain.Testing;
using Xunit;

namespace DigitalBrain.Tests.Unit;

public sealed class PlasticityAndHomeostasisFacts
{
    private sealed record StartSignal(int Step) : Signal;
    private sealed record HopSignal(int Step) : Signal;
    private sealed record GoalSignal(int Step) : Signal;

    [Fact]
    public async Task CausalStdpSynthesizesDirectShortcutAndBypassesIntermediateNeurons()
    {
        var ct = TestContext.Current.CancellationToken;
        var options = new BrainOptions
        {
            DefaultThreshold = 0.35f,
            Learning = new LearningOptions { Rate = 0.15f, ShortcutThreshold = 0.35f, HopDecay = 0.9f },
        };
        var engine = new HebbianPlasticityEngine(options, shortcutWindow: 3, shortcutGain: 4f, detourDecayMultiplier: 2f);
        await using var host = TestBrainHost.Create("stdp-shortcut", options, engine);

        var (nA, nB, nC, nD) = await WireFourHopChainAsync(host.Brain, ct);
        var firstReply = await host.Brain.AskAsync<GoalSignal>(new StartSignal(1), ct);
        Assert.Equal(4, nA.ActivationCount + nB.ActivationCount + nC.ActivationCount + nD.ActivationCount);

        for (var i = 0; i < 6; i++) { await host.Brain.LearnAsync(firstReply.Cause, Outcome.Success, ct); }

        var before = (nA.ActivationCount, nB.ActivationCount, nC.ActivationCount, nD.ActivationCount);
        _ = await host.Brain.AskAsync<GoalSignal>(new StartSignal(2), ct);

        Assert.Equal((1, 0, 0, 1), (nA.ActivationCount - before.Item1, nB.ActivationCount - before.Item2, nC.ActivationCount - before.Item3, nD.ActivationCount - before.Item4));
        var synapses = await host.Brain.GetSynapsesAsync(ct);
        Assert.Contains(synapses.OfType<WeightedSynapse>(), s => s.Source == NeuronTarget.Of(nA.Id) && s.Target == NeuronTarget.Of(nD.Id) && s.EffectiveWeight >= options.DefaultThreshold);
    }

    [Fact]
    public async Task MexicanHatHexagonalPlasticityFormsInhibitoryAnnulusAndCapsExcitatoryDegree()
    {
        var ct = TestContext.Current.CancellationToken;
        var engine = new HebbianPlasticityEngine();
        await using var host = TestBrainHost.Create("hex-grid", engine: engine);

        var coords = await MountFiveByFiveGridAsync(host.Brain, ct);
        var mhatOptions = new MexicanHatOptions { ExcitationRadius = 1.45f, InhibitionRadius = 2.6f, MaxExcitatoryDegree = 6 };
        await engine.ApplyMexicanHatAsync(coords, mhatOptions, useCosine: false, ct);

        var synapses = (await host.Brain.GetSynapsesAsync(ct)).OfType<WeightedSynapse>().ToArray();
        Assert.Contains(synapses, static s => s.EffectiveWeight < 0f);
        Assert.Contains(synapses, static s => s.EffectiveWeight > 0f);

        var meanDegree = HexagonalGridPlasticity.ComputeMeanExcitatoryDegree(synapses, coords.Keys);
        Assert.InRange(meanDegree, 1f, 6f);

        var center = new NeuronId(host.Brain.Id, "grid", "2_2");
        Assert.InRange(synapses.Count(s => s.Source == NeuronTarget.Of(center) && s.EffectiveWeight > 0f), 1, 6);
    }

    private static async ValueTask<Dictionary<NeuronId, float[]>> MountFiveByFiveGridAsync(Brain brain, CancellationToken ct)
    {
        var coords = new Dictionary<NeuronId, float[]>(25);
        for (var x = 0; x < 5; x++)
        {
            for (var y = 0; y < 5; y++)
            {
                var id = new NeuronId(brain.Id, "grid", $"{x}_{y}");
                await brain.MountAsync(new DelegateNeuron(id, static _ => []), ct);
                coords[id] = [x, y];
            }
        }

        return coords;
    }

    private static async ValueTask<(DelegateNeuron A, DelegateNeuron B, DelegateNeuron C, DelegateNeuron D)> WireFourHopChainAsync(
        Brain brain,
        CancellationToken ct)
    {
        var nA = new DelegateNeuron(new NeuronId(brain.Id, "chain", "a"), static s => s is StartSignal st ? [new HopSignal(st.Step)] : []);
        var nB = new DelegateNeuron(new NeuronId(brain.Id, "chain", "b"), static s => s is HopSignal h ? [new HopSignal(h.Step)] : []);
        var nC = new DelegateNeuron(new NeuronId(brain.Id, "chain", "c"), static s => s is HopSignal h ? [new HopSignal(h.Step)] : []);
        var nD = new DelegateNeuron(new NeuronId(brain.Id, "chain", "d"), static s => s is HopSignal h ? [new GoalSignal(h.Step)] : []);

        await brain.MountAsync(nA, ct);
        await brain.MountAsync(nB, ct);
        await brain.MountAsync(nC, ct);
        await brain.MountAsync(nD, ct);

        await brain.ConnectAsync(new WeightedSynapse(new SynapseId("in:a"), NeuronTarget.All, NeuronTarget.Of(nA.Id), 0.95f, isPlastic: false, signalType: SignalTypes.Of<StartSignal>()), ct);
        await brain.ConnectAsync(new WeightedSynapse(new SynapseId("c:ab"), NeuronTarget.Of(nA.Id), NeuronTarget.Of(nB.Id), 0.85f, isPlastic: true), ct);
        await brain.ConnectAsync(new WeightedSynapse(new SynapseId("c:bc"), NeuronTarget.Of(nB.Id), NeuronTarget.Of(nC.Id), 0.85f, isPlastic: true), ct);
        await brain.ConnectAsync(new WeightedSynapse(new SynapseId("c:cd"), NeuronTarget.Of(nC.Id), NeuronTarget.Of(nD.Id), 0.85f, isPlastic: true), ct);
        return (nA, nB, nC, nD);
    }
}
