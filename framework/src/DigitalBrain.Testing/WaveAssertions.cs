using Xunit;

namespace DigitalBrain.Testing;

public static class WaveAssertions
{
    public static TSignal AssertFired<TSignal>(IReadOnlyList<SignalEnvelope> wave) where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(wave);
        var match = wave.Select(static e => e.Payload).OfType<TSignal>().FirstOrDefault();
        Assert.NotNull(match);
        return match;
    }

    public static SynapseVetoed AssertVetoed(IReadOnlyList<SignalEnvelope> wave, NeuronId blockedNeuronId)
    {
        ArgumentNullException.ThrowIfNull(wave);
        var veto = wave.Select(static e => e.Payload)
            .OfType<SynapseVetoed>()
            .FirstOrDefault(v => v.BlockedNeuronId == blockedNeuronId);
        Assert.NotNull(veto);
        return veto;
    }

    public static void AssertNotActivated(DelegateNeuron neuron)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        Assert.Equal(0, neuron.ActivationCount);
    }

    public static void AssertDeltaStrengthened(IBrain brain, SynapseId synapseId)
    {
        ArgumentNullException.ThrowIfNull(brain);
        var synapse = brain.GetSynapses().OfType<IWeightedSynapse>().FirstOrDefault(s => s.Id == synapseId);
        Assert.True(synapse is not null && synapse.Weight.LearnedDelta > 0f, $"Expected positive learned delta for '{synapseId}'.");
    }

    public static void AssertDeltaInhibited(IBrain brain, SynapseId synapseId)
    {
        ArgumentNullException.ThrowIfNull(brain);
        var synapse = brain.GetSynapses().OfType<IWeightedSynapse>().FirstOrDefault(s => s.Id == synapseId);
        Assert.True(synapse is not null && synapse.Weight.LearnedDelta < 0f, $"Expected negative learned delta for '{synapseId}'.");
    }
}
