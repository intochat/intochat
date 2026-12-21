using System.Globalization;
using Xunit;

namespace DigitalBrain.Testing;

public static class WaveAssertions
{
    public static TSignal AssertFired<TSignal>(this IReadOnlyList<SignalEnvelope> wave) where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(wave);
        var match = wave.Select(static e => e.Payload).OfType<TSignal>().FirstOrDefault();
        Assert.NotNull(match);
        return match;
    }

    public static void AssertNotActivated(this DelegateNeuron neuron)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        Assert.Equal(0, neuron.ActivationCount);
    }

    public static void AssertLearnedDeltaPositive(this IBrain brain, SynapseId synapseId)
    {
        ArgumentNullException.ThrowIfNull(brain);
        var synapse = brain.GetSynapses().OfType<Synapse>().FirstOrDefault(s => s.Id == synapseId);
        Assert.True(
            synapse is not null && synapse.LearnedDelta > 0f,
            $"Expected positive LearnedDelta for '{synapseId}', actual: {synapse?.LearnedDelta.ToString(CultureInfo.InvariantCulture) ?? "<missing>"}.");
    }

    public static void AssertLearnedDeltaNegative(this IBrain brain, SynapseId synapseId)
    {
        ArgumentNullException.ThrowIfNull(brain);
        var synapse = brain.GetSynapses().OfType<Synapse>().FirstOrDefault(s => s.Id == synapseId);
        Assert.True(
            synapse is not null && synapse.LearnedDelta < 0f,
            $"Expected negative LearnedDelta for '{synapseId}', actual: {synapse?.LearnedDelta.ToString(CultureInfo.InvariantCulture) ?? "<missing>"}.");
    }
}
