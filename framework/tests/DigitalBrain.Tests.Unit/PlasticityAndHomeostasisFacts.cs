using DigitalBrain.Engine;
using DigitalBrain.Engine.Synapses;
using DigitalBrain.Testing;
using Xunit;

namespace DigitalBrain.Tests.Unit;

public sealed class PlasticityAndHomeostasisFacts
{
    private sealed record StartSignal(int Step) : Signal;
    private sealed record HopSignal(int Step) : Signal;
    private sealed record StepOneSignal(int Step) : Signal;
    private sealed record StepTwoSignal(int Step) : Signal;
    private sealed record GoalSignal(int Step) : Signal;

    [Fact]
    public async Task CausalStdpSynthesizesTypeSafeDirectShortcutAndBypassesIntermediateNeurons()
    {
        var ct = TestContext.Current.CancellationToken;
        var options = CreateStdpOptions();
        await using var host = TestBrainHost.Create("stdp-shortcut", options);

        var (nA, nB, nC, nD) = await WireFourHopChainAsync(host.Brain, ct);
        var firstReply = await host.Brain.AskAsync<GoalSignal>(new StartSignal(1), ct);
        Assert.Equal(4, nA.ActivationCount + nB.ActivationCount + nC.ActivationCount + nD.ActivationCount);

        for (var i = 0; i < 6; i++) { await host.Brain.LearnAsync(firstReply.Cause, Outcome.Success, ct); }

        var before = (nA.ActivationCount, nB.ActivationCount, nC.ActivationCount, nD.ActivationCount);
        _ = await host.Brain.AskAsync<GoalSignal>(new StartSignal(2), ct);

        Assert.Equal((1, 0, 0, 1), (nA.ActivationCount - before.Item1, nB.ActivationCount - before.Item2, nC.ActivationCount - before.Item3, nD.ActivationCount - before.Item4));
        var synapses = (await host.Brain.GetSynapsesAsync(ct)).OfType<WeightedSynapse>().ToArray();
        var shortcut = Assert.Single(synapses, s => s.Id.Value.StartsWith("stdp:", StringComparison.Ordinal) && s.Source == nA.Id && s.Target == nD.Id);
        Assert.Equal(SignalName.Of<HopSignal>(), shortcut.SignalType);

        var outgoingSum = synapses.Where(s => s.Source == (NeuronTarget)nA.Id && s.EffectiveWeight > 0f).Sum(static s => s.EffectiveWeight);
        Assert.True(outgoingSum <= options.Learning.RowExcitatoryBudget + 1e-3f);
    }

    [Fact]
    public async Task CausalStdpNeverBreaksHeterogeneousSignalTransformingCircuit()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = TestBrainHost.Create("stdp-hetero", CreateStdpOptions());

        var (nA, _, nC) = await WireHeterogeneousChainAsync(host.Brain, ct);
        var reply = await host.Brain.AskAsync<GoalSignal>(new StartSignal(1), ct);
        Assert.Equal(1, reply.Signal.Step);

        for (var i = 0; i < 10; i++) { await host.Brain.LearnAsync(reply.Cause, Outcome.Success, ct); }

        var synapses = (await host.Brain.GetSynapsesAsync(ct)).OfType<WeightedSynapse>().ToArray();
        Assert.DoesNotContain(synapses, s => s.Source == nA.Id && s.Target == nC.Id);

        var after = await host.Brain.AskAsync<GoalSignal>(new StartSignal(2), ct);
        Assert.Equal(2, after.Signal.Step);
    }

    [Fact]
    public async Task InhibitorySynapseAndRowExcitatoryBudgetEnforceSparseHomeostasis()
    {
        var ct = TestContext.Current.CancellationToken;
        var options = new BrainOptions { DefaultThreshold = 0.25f, Learning = new LearningOptions { Rate = 0.25f, RowExcitatoryBudget = 1.2f } };
        await using var host = TestBrainHost.Create("homeostasis", options);

        var (src, vetoed) = await WireHomeostasisCircuitAsync(host.Brain, ct);
        var wave = await host.PropagateAndRecordAsync(new StartSignal(1), ct);
        vetoed.AssertNotActivated();
        await host.Brain.LearnAsync(wave[0].Cause, Outcome.Success, ct);

        var plasticSum = (await host.Brain.GetSynapsesAsync(ct)).OfType<WeightedSynapse>()
            .Where(s => s.Source == (NeuronTarget)src.Id && s.IsPlastic && s.EffectiveWeight > 0f)
            .Sum(static s => s.EffectiveWeight);
        Assert.True(plasticSum <= options.Learning.RowExcitatoryBudget + 1e-3f);

        var nextWave = await host.PropagateAndRecordAsync(new StartSignal(2), ct);
        Assert.Contains(nextWave, static i => i.Signal is GoalSignal { Step: 2 });
    }

    private static BrainOptions CreateStdpOptions() => new()
    {
        DefaultThreshold = 0.35f,
        Learning = new LearningOptions
        {
            EnableCausalShortcuts = true,
            Rate = 0.15f,
            ShortcutThreshold = 0.35f,
            ShortcutGain = 4f,
            DetourDecayMultiplier = 2f,
            HopDecay = 0.9f,
        },
    };

    private static async ValueTask MountAllAsync(Brain brain, INeuron[] neurons, CancellationToken ct)
    {
        for (var i = 0; i < neurons.Length; i++) { await brain.MountAsync(neurons[i], ct); }
    }

    private static async ValueTask<(DelegateNeuron Src, DelegateNeuron Vetoed)> WireHomeostasisCircuitAsync(Brain brain, CancellationToken ct)
    {
        var src = new DelegateNeuron(new NeuronId(brain.Id, "n", "src"), static s => s is StartSignal st ? [new HopSignal(st.Step)] : []);
        var dst1 = new DelegateNeuron(new NeuronId(brain.Id, "n", "d1"), static s => s is HopSignal h ? [new GoalSignal(h.Step)] : []);
        var dst2 = new DelegateNeuron(new NeuronId(brain.Id, "n", "d2"), static s => s is HopSignal h ? [new GoalSignal(h.Step)] : []);
        var vetoed = new DelegateNeuron(new NeuronId(brain.Id, "n", "veto"), static s => s is HopSignal h ? [new GoalSignal(h.Step)] : []);
        await MountAllAsync(brain, [src, dst1, dst2, vetoed], ct);

        await brain.ConnectAsync(WeightedSynapse.For<StartSignal>(new SynapseId("in"), NeuronTarget.All, src.Id, 0.95f), ct);
        await brain.ConnectAsync(new WeightedSynapse(new SynapseId("e:1"), src.Id, dst1.Id, 0.85f, isPlastic: true), ct);
        await brain.ConnectAsync(new WeightedSynapse(new SynapseId("e:2"), src.Id, dst2.Id, 0.85f, isPlastic: true), ct);
        await brain.ConnectAsync(new WeightedSynapse(new SynapseId("e:v-ex"), src.Id, vetoed.Id, 0.95f), ct);
        await brain.ConnectAsync(new WeightedSynapse(new SynapseId("e:v-in"), src.Id, vetoed.Id, -0.30f), ct);
        return (src, vetoed);
    }

    private static async ValueTask<(DelegateNeuron A, DelegateNeuron B, DelegateNeuron C, DelegateNeuron D)> WireFourHopChainAsync(Brain brain, CancellationToken ct)
    {
        var nA = new DelegateNeuron(new NeuronId(brain.Id, "chain", "a"), static s => s is StartSignal st ? [new HopSignal(st.Step)] : []);
        var nB = new DelegateNeuron(new NeuronId(brain.Id, "chain", "b"), static s => s is HopSignal h ? [new HopSignal(h.Step)] : []);
        var nC = new DelegateNeuron(new NeuronId(brain.Id, "chain", "c"), static s => s is HopSignal h ? [new HopSignal(h.Step)] : []);
        var nD = new DelegateNeuron(new NeuronId(brain.Id, "chain", "d"), static s => s is HopSignal h ? [new GoalSignal(h.Step)] : []);
        await MountAllAsync(brain, [nA, nB, nC, nD], ct);

        await brain.ConnectAsync(WeightedSynapse.For<StartSignal>(new SynapseId("in:a"), NeuronTarget.All, nA.Id, 0.95f), ct);
        await brain.ConnectAsync(new WeightedSynapse(new SynapseId("c:ab"), nA.Id, nB.Id, 0.85f, isPlastic: true), ct);
        await brain.ConnectAsync(new WeightedSynapse(new SynapseId("c:bc"), nB.Id, nC.Id, 0.85f, isPlastic: true), ct);
        await brain.ConnectAsync(new WeightedSynapse(new SynapseId("c:cd"), nC.Id, nD.Id, 0.85f, isPlastic: true), ct);
        return (nA, nB, nC, nD);
    }

    private static async ValueTask<(DelegateNeuron A, DelegateNeuron B, DelegateNeuron C)> WireHeterogeneousChainAsync(Brain brain, CancellationToken ct)
    {
        var nA = new DelegateNeuron(new NeuronId(brain.Id, "het", "a"), static s => s is StartSignal st ? [new StepOneSignal(st.Step)] : []);
        var nB = new DelegateNeuron(new NeuronId(brain.Id, "het", "b"), static s => s is StepOneSignal s1 ? [new StepTwoSignal(s1.Step)] : []);
        var nC = new DelegateNeuron(new NeuronId(brain.Id, "het", "c"), static s => s is StepTwoSignal s2
            ? [new GoalSignal(s2.Step)]
            : throw new InvalidOperationException($"Unexpected signal '{SignalName.Of(s)}' at C."));
        await MountAllAsync(brain, [nA, nB, nC], ct);

        await brain.ConnectAsync(WeightedSynapse.For<StartSignal>(new SynapseId("h:in"), NeuronTarget.All, nA.Id, 0.95f), ct);
        await brain.ConnectAsync(WeightedSynapse.For<StepOneSignal>(new SynapseId("h:ab"), nA.Id, nB.Id, 0.85f, isPlastic: true), ct);
        await brain.ConnectAsync(WeightedSynapse.For<StepTwoSignal>(new SynapseId("h:bc"), nB.Id, nC.Id, 0.85f, isPlastic: true), ct);
        return (nA, nB, nC);
    }
}
