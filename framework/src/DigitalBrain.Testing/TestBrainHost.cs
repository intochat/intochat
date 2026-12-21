using DigitalBrain.Configuration;
using DigitalBrain.Information;
using DigitalBrain.Streams;
using DigitalBrain.Topology;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace DigitalBrain.Testing;

public sealed class SignalRecorder
{
    private readonly List<SignalEnvelope> _recorded = [];

    public IReadOnlyList<SignalEnvelope> Envelopes => _recorded;

    public void Record(SignalEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        _recorded.Add(envelope);
    }

    public void Clear() => _recorded.Clear();

    public IReadOnlyList<TSignal> OfType<TSignal>() where TSignal : Signal
        => [.. _recorded.Select(static e => e.Payload).OfType<TSignal>()];
}

public sealed class TestBrainHost : IAsyncDisposable
{
    private readonly InMemorySynapseGraph _graph;

    private TestBrainHost(IBrain brain, InMemorySynapseGraph graph, FakeTimeProvider time, SignalRecorder recorder)
    {
        Brain = brain;
        _graph = graph;
        Time = time;
        Recorder = recorder;
    }

    public IBrain Brain { get; }

    public FakeTimeProvider Time { get; }

    public SignalRecorder Recorder { get; }

    public static TestBrainHost Create(
        string brainId = "test-brain",
        BrainConfig? config = null,
        DateTimeOffset? startTime = null,
        ISignalStream? signalStream = null,
        IInformationStore? informationStore = null)
    {
        var time = new FakeTimeProvider(startTime ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var graph = new InMemorySynapseGraph();
        var builder = new BrainBuilder(new BrainId(brainId), config)
            .WithSynapseGraph(graph)
            .WithTimeProvider(time);
        if (signalStream is not null) { _ = builder.WithSignalStream(signalStream); }
        if (informationStore is not null) { _ = builder.WithInformationStore(informationStore); }
        return new TestBrainHost(builder.Build(), graph, time, new SignalRecorder());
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
            Recorder.Record(envelope);
            wave.Add(envelope);
        }

        return wave;
    }

    public float GetSynapseEffectiveWeight(SynapseId synapseId) => _graph.GetEffectiveWeight(synapseId);

    public void AssertSynapseEffectiveWeight(SynapseId synapseId, float expected, float tolerance = 1e-4f)
    {
        var actual = _graph.GetEffectiveWeight(synapseId);
        Assert.InRange(actual, expected - tolerance, expected + tolerance);
    }

    public ValueTask DisposeAsync() => Brain.DisposeAsync();
}
