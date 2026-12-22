using System.Globalization;
using DigitalBrain.Streams;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace DigitalBrain.Testing;

public sealed class TestBrainHost : IAsyncDisposable
{
    private TestBrainHost(IBrain brain, FakeTimeProvider time)
    {
        Brain = brain;
        Time = time;
    }

    public IBrain Brain { get; }

    public FakeTimeProvider Time { get; }

    public static TestBrainHost Create(
        string brainId = "test-brain",
        BrainOptions? options = null,
        DateTimeOffset? startTime = null,
        ISignalStream? signalStream = null)
    {
        var time = new FakeTimeProvider(startTime ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var brain = new Brain(new BrainId(brainId), options, signalStream: signalStream, timeProvider: time);
        return new TestBrainHost(brain, time);
    }

    public void AdvanceTime(TimeSpan delta) => Time.Advance(delta);

    public async ValueTask<IReadOnlyList<SignalEnvelope>> StimulateAndRecordAsync(
        Signal stimulus,
        StimulusOptions? options = null,
        CancellationToken ct = default)
        => await StimulateAndRecordAsync([stimulus], options, ct);

    public async ValueTask<IReadOnlyList<SignalEnvelope>> StimulateAndRecordAsync(
        IReadOnlyList<Signal> stimuli,
        StimulusOptions? options = null,
        CancellationToken ct = default)
    {
        var wave = new List<SignalEnvelope>();
        await foreach (var envelope in Brain.StimulateAsync(stimuli, options, ct))
        {
            wave.Add(envelope);
        }

        return wave;
    }

    public async ValueTask<float> GetSynapseEffectiveWeightAsync(string synapseId, CancellationToken ct = default)
        => (await Brain.GetSynapsesAsync(ct)).OfType<Synapse>().FirstOrDefault(s => s.Id == synapseId)?.EffectiveWeight ?? 0f;

    public async ValueTask AssertSynapseEffectiveWeightAsync(
        string synapseId,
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

    public static async ValueTask AssertLearnedDeltaPositiveAsync(
        this IBrain brain,
        string synapseId,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(brain);
        var synapse = (await brain.GetSynapsesAsync(ct)).OfType<Synapse>().FirstOrDefault(s => s.Id == synapseId);
        Assert.True(
            synapse is not null && synapse.LearnedDelta > 0f,
            $"Expected positive LearnedDelta for '{synapseId}', actual: {synapse?.LearnedDelta.ToString(CultureInfo.InvariantCulture) ?? "<missing>"}.");
    }

    public static async ValueTask AssertLearnedDeltaNegativeAsync(
        this IBrain brain,
        string synapseId,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(brain);
        var synapse = (await brain.GetSynapsesAsync(ct)).OfType<Synapse>().FirstOrDefault(s => s.Id == synapseId);
        Assert.True(
            synapse is not null && synapse.LearnedDelta < 0f,
            $"Expected negative LearnedDelta for '{synapseId}', actual: {synapse?.LearnedDelta.ToString(CultureInfo.InvariantCulture) ?? "<missing>"}.");
    }
}
