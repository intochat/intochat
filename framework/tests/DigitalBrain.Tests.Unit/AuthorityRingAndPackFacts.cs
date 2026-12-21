using DigitalBrain.Plasticity;
using DigitalBrain.Specifications;
using DigitalBrain.Synapses;
using DigitalBrain.Testing;
using Xunit;

namespace DigitalBrain.Tests.Unit;

public sealed class AuthorityRingAndPackFacts
{
    [Fact]
    public async Task ImportedControlSynapsesCannotVetoOrSilenceOwnerOrKernelNeurons()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = TestBrainHost.Create("ring-brain");
        var kernelId = new NeuronId(host.Brain.Id, new NeuronType("core"), new NeuronKey("kernel"));
        var kernel = new DelegateNeuron(kernelId, _ => [new PongSignal("kernel")], ring: AuthorityRing.Kernel);

        await host.Brain.MountAsync(kernel, ct);
        await host.Brain.ConnectAsync(new WeightedSynapse(new SynapseId("w-owner"), NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(kernelId), 0.8f, ring: AuthorityRing.Owner), ct);
        await host.Brain.ConnectAsync(new VetoSynapse(new SynapseId("v-imported"), NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(kernelId), SignalSpecifications.Any(), "blocked", ring: AuthorityRing.Imported), ct);
        await host.Brain.ConnectAsync(new ModulatorySynapse(new SynapseId("m-imported"), NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(kernelId), SignalSpecifications.Any(), gainMultiplier: 0f, ring: AuthorityRing.Imported), ct);

        var wave = await host.StimulateAndRecordAsync(new PingSignal("try"), ct: ct);
        var pong = WaveAssertions.AssertFired<PongSignal>(wave);
        Assert.Equal("kernel", pong.From);
        Assert.Equal(1, kernel.ActivationCount);
    }

    [Fact]
    public async Task ImportedRelayCannotForceActivateKernelNeuron()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = TestBrainHost.Create("relay-ring-brain");
        var kernelId = new NeuronId(host.Brain.Id, new NeuronType("core"), new NeuronKey("kernel"));
        var kernel = new DelegateNeuron(kernelId, _ => [new PongSignal("kernel")], ring: AuthorityRing.Kernel);

        await host.Brain.MountAsync(kernel, ct);
        await host.Brain.ConnectAsync(new RelaySynapse(new SynapseId("r-imported"), NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(kernelId), SignalSpecifications.Any(), activationScore: 1.0f, ring: AuthorityRing.Imported), ct);

        _ = await host.StimulateAndRecordAsync(new PingSignal("try"), ct: ct);
        WaveAssertions.AssertNotActivated(kernel);
    }

    [Fact]
    public async Task OwnerVetoDeterministicallyBlocksImportedTargetAndEmitsDiagnostic()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = TestBrainHost.Create("veto-brain");
        var targetId = new NeuronId(host.Brain.Id, new NeuronType("plugin"), new NeuronKey("t1"));
        var target = new DelegateNeuron(targetId, _ => [new PongSignal("t1")], ring: AuthorityRing.Imported);

        await host.Brain.MountAsync(target, ct);
        await host.Brain.ConnectAsync(new WeightedSynapse(new SynapseId("w"), NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(targetId), 0.9f), ct);
        await host.Brain.ConnectAsync(new VetoSynapse(new SynapseId("v"), NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(targetId), SignalSpecifications.Any(), "policy-denied", ring: AuthorityRing.Owner), ct);

        var wave = await host.StimulateAndRecordAsync(new PingSignal("blocked"), ct: ct);
        WaveAssertions.AssertNotActivated(target);
        var veto = WaveAssertions.AssertVetoed(wave, targetId);
        Assert.Equal("policy-denied", veto.Reason);
    }

    [Fact]
    public async Task MountPackClampsRingIsolatesDeltasAndUnmountsCleanly()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = TestBrainHost.Create("pack-brain");
        var targetId = new NeuronId(host.Brain.Id, new NeuronType("worker"), new NeuronKey("p1"));
        var target = new DelegateNeuron(targetId, _ => [new PongSignal("p1")]);
        var packId = new PackId("community-pack");
        var synId = new SynapseId("pack-syn");

        await host.Brain.MountAsync(target, ct);
        await host.Brain.MountPackAsync(packId, [
            new PlasticWeightedSynapse(synId, NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(targetId), 0.5f, ring: AuthorityRing.Kernel),
        ], maxRing: AuthorityRing.Imported, ct: ct);

        var mounted = Assert.Single(host.Brain.GetSynapses());
        Assert.Equal(AuthorityRing.Imported, mounted.Ring);
        Assert.Equal(packId, mounted.PackId);

        var wave = await host.StimulateAndRecordAsync(new PingSignal("go"), ct: ct);
        await host.Brain.FeedbackAsync(wave[0].TraceId, OutcomeValence.Positive, ct);
        WaveAssertions.AssertDeltaStrengthened(host.Brain, synId, packId);
        Assert.Empty(host.Brain.GetLearnedDeltas(new PackId("other-pack")));

        await host.Brain.UnmountPackAsync(packId, ct);
        Assert.Empty(host.Brain.GetSynapses());
    }
}
