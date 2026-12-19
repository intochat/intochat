using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Signals;

namespace DigitalBrain.Tests.Unit.Kernel;

[Signal("probe.telemetry.ping")]
public sealed record TelemetryPing(int Sequence, string SecretBody) : Signal;

[Signal("probe.telemetry.pong")]
public sealed record TelemetryPong(int Sequence, string SecretBody) : Signal;

[Signal("probe.telemetry.extra")]
public sealed record TelemetryExtra(int Sequence) : Signal;

public interface IPingSource
{
    Task Emit(int value, string secretBody);
}

public interface IOtherPingSource
{
    Task Emit(int value, string secretBody);
}

public interface IExtraSource
{
    Task EmitPing(int value);
    Task EmitExtra(int value);
}

public interface IPingReactor
{
    Task<int[]> Received();
}

public interface IHybridReactor
{
    Task SubscribeExtraBrainWide();
    Task SubscribePingBrainWide();
    Task FollowExtraFrom(NeuronId source);
    Task DropBrainWide();
    Task<int[]> ReceivedPings();
    Task<int[]> ReceivedExtras();
}

public sealed record CounterRecord(int Last)
{
    public CounterRecord() : this(0) { }
}

public sealed record ReactorRecord(int[] Received)
{
    public ReactorRecord() : this([]) { }
}

public sealed record HybridReactorRecord(int[] Pings, int[] Extras)
{
    public HybridReactorRecord() : this([], []) { }
}

[Neuron("probe.os09.source")]
public sealed class PingSourceNeuron : Neuron<CounterRecord>, IPingSource
{
    public Task Emit(int value, string secretBody)
        => Save(new CounterRecord(value), new TelemetryPing(value, secretBody));
}

[Neuron("probe.os09.other-source")]
public sealed class OtherPingSourceNeuron : Neuron<CounterRecord>, IOtherPingSource
{
    public Task Emit(int value, string secretBody)
        => Save(new CounterRecord(value), new TelemetryPing(value, secretBody));
}

[Neuron("probe.os09.reactor")]
[Reacts(typeof(IPingSource), typeof(TelemetryPing))]
public sealed class DeclarativePingReactorNeuron : Neuron<ReactorRecord>, IPingReactor
{
    public Task<int[]> Received() => Task.FromResult(State?.Received ?? []);

    [On]
    public Task On(TelemetryPing signal)
    {
        var next = (State?.Received ?? []).Append(signal.Sequence).ToArray();
        return Save(new ReactorRecord(next), new TelemetryPong(signal.Sequence, signal.SecretBody));
    }
}

[Neuron("probe.os09.self-emitter")]
[Reacts(typeof(SelfEmittingReactorNeuron), typeof(TelemetryPing))]
[Reacts(typeof(IPingSource), typeof(TelemetryPing))]
public sealed class SelfEmittingReactorNeuron : Neuron<ReactorRecord>, IPingReactor
{
    public Task<int[]> Received() => Task.FromResult(State?.Received ?? []);

    [On]
    public Task On(TelemetryPing signal)
    {
        var next = (State?.Received ?? []).Append(signal.Sequence).ToArray();
        return Save(new ReactorRecord(next), new TelemetryPing(signal.Sequence + 1000, signal.SecretBody));
    }
}

[Neuron("probe.os09.failing-reactor")]
[Reacts(typeof(IPingSource), typeof(TelemetryPing))]
public sealed class FailingReactorNeuron : Neuron
{
    [On]
    public Task On(TelemetryPing signal)
    {
        _ = Id;
        throw new InvalidOperationException($"Boom: {signal.SecretBody}");
    }
}

[Neuron("probe.os09.manifest-reactor")]
public sealed class ManifestOnlyReactorNeuron : Neuron<ReactorRecord>, IPingReactor
{
    public Task<int[]> Received() => Task.FromResult(State?.Received ?? []);

    [On]
    public Task On(TelemetryPing signal)
    {
        var next = (State?.Received ?? []).Append(signal.Sequence).ToArray();
        return Store(new ReactorRecord(next));
    }
}

[Neuron("probe.os09.extra-source")]
public sealed class ExtraSourceNeuron : Neuron<CounterRecord>, IExtraSource
{
    public Task EmitPing(int value) => Save(new CounterRecord(value), new TelemetryPing(value, "extra"));
    public Task EmitExtra(int value) => Save(new CounterRecord(value), new TelemetryExtra(value));
}

[Neuron("probe.os09.hybrid-reactor")]
[Reacts(typeof(IPingSource), typeof(TelemetryPing))]
public sealed class HybridReactsAndImperativeNeuron : Neuron<HybridReactorRecord>, IHybridReactor
{
    public Task SubscribeExtraBrainWide() => Context.Wires.EnsureBrainWide(typeof(TelemetryExtra));
    public Task SubscribePingBrainWide() => Context.Wires.EnsureBrainWide(typeof(TelemetryPing));
    public Task FollowExtraFrom(NeuronId source) => Context.Wires.Ensure<TelemetryExtra>(source);
    public Task DropBrainWide() => Context.Wires.RemoveBrainWide();
    public Task<int[]> ReceivedPings() => Task.FromResult(State?.Pings ?? []);
    public Task<int[]> ReceivedExtras() => Task.FromResult(State?.Extras ?? []);

    [On]
    public Task On(TelemetryPing signal)
    {
        var current = State ?? new HybridReactorRecord();
        return Store(current with { Pings = [.. current.Pings, signal.Sequence] });
    }

    [On]
    public Task On(TelemetryExtra signal)
    {
        var current = State ?? new HybridReactorRecord();
        return Store(current with { Extras = [.. current.Extras, signal.Sequence] });
    }
}

internal sealed class StubJournalView(SubscriptionIndex subscriptions, IReadOnlyList<AliasMark> marks) : IJournalView
{
    public Position Last => marks.Count == 0 ? new Position(0) : marks.Max(m => m.Last);
    public SubscriptionIndex Subscriptions { get; } = subscriptions;
    public Position FloorOf(NeuronId? publisher) => new(0);
    public Position LastOf(NeuronId publisher) => marks.Where(m => m.Publisher == publisher).Select(m => m.Last).DefaultIfEmpty(new Position(0)).Max();
    public IEnumerable<AliasMark> Marks(NeuronId? publisher) => publisher is null ? marks : marks.Where(m => m.Publisher == publisher.Value);
    public long SequenceAt(NeuronId publisher, Position position) => position.Value;
    public Task<JournalPage> ReadAfter(Position after, NeuronId? publisher, int limit, CancellationToken ct) => Task.FromResult(new JournalPage(new Position(0), Last, []));
}
