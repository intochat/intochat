using System.Globalization;
using DigitalBrain.Engine;
using DigitalBrain.Engine.Runtime;
using DigitalBrain.Engine.Synapses;
using Xunit;

namespace DigitalBrain.Testing;

public sealed class TestBrainHost : IAsyncDisposable
{
    private TestBrainHost(Brain brain)
    {
        Brain = brain;
    }

    public Brain Brain { get; }

    public static TestBrainHost Create(
        string brainId = "test-brain",
        BrainOptions? options = null,
        IBrainEngine? engine = null,
        INeuronRuntime? neuronRuntime = null,
        ISignalStream? signalStream = null)
    {
        var brain = new Brain(new BrainId(brainId), options, engine, neuronRuntime, signalStream);
        return new TestBrainHost(brain);
    }

    public async ValueTask<IReadOnlyList<Impulse<Signal>>> PropagateAndRecordAsync(
        Signal signal,
        CancellationToken ct = default)
    {
        var wave = new List<Impulse<Signal>>();
        await foreach (var impulse in Brain.PropagateAsync(signal, ct))
        {
            wave.Add(impulse);
        }

        return wave;
    }

    public async ValueTask<float> GetSynapseEffectiveWeightAsync(SynapseId synapseId, CancellationToken ct = default)
        => (await Brain.GetSynapsesAsync(ct)).OfType<WeightedSynapse>().FirstOrDefault(s => s.Id == synapseId)?.EffectiveWeight ?? 0f;

    public async ValueTask AssertSynapseEffectiveWeightAsync(
        SynapseId synapseId,
        float expected,
        float tolerance = 1e-4f,
        CancellationToken ct = default)
    {
        var actual = await GetSynapseEffectiveWeightAsync(synapseId, ct);
        Assert.InRange(actual, expected - tolerance, expected + tolerance);
    }

    public ValueTask DisposeAsync() => Brain.DisposeAsync();
}

public static class WaveAssertions
{
    public static TSignal AssertEmitted<TSignal>(this IReadOnlyList<Impulse<Signal>> wave) where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(wave);
        var match = wave.Where(static i => i.Source is not null).Select(static i => i.Signal).OfType<TSignal>().FirstOrDefault();
        Assert.NotNull(match);
        return match;
    }

    public static void AssertNotActivated(this DelegateNeuron neuron)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        Assert.Equal(0, neuron.ActivationCount);
    }

    public static async ValueTask AssertPersonalDeltaPositiveAsync(
        this IBrain brain,
        SynapseId synapseId,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(brain);
        var synapse = (await brain.GetSynapsesAsync(ct)).OfType<WeightedSynapse>().FirstOrDefault(s => s.Id == synapseId);
        Assert.True(
            synapse is not null && synapse.PersonalDelta > 0f,
            $"Expected positive PersonalDelta for '{synapseId}', actual: {synapse?.PersonalDelta.ToString(CultureInfo.InvariantCulture) ?? "<missing>"}.");
    }

    public static async ValueTask AssertPersonalDeltaNegativeAsync(
        this IBrain brain,
        SynapseId synapseId,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(brain);
        var synapse = (await brain.GetSynapsesAsync(ct)).OfType<WeightedSynapse>().FirstOrDefault(s => s.Id == synapseId);
        Assert.True(
            synapse is not null && synapse.PersonalDelta < 0f,
            $"Expected negative PersonalDelta for '{synapseId}', actual: {synapse?.PersonalDelta.ToString(CultureInfo.InvariantCulture) ?? "<missing>"}.");
    }
}
