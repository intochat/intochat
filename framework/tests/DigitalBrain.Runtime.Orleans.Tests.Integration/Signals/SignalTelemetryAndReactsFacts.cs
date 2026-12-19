using System.Collections.Concurrent;
using System.Diagnostics;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Tests.Integration.Hosting;
using DigitalBrain.Runtime.Orleans.Tests.Integration.Synapses;
using DigitalBrain.Signals;
using DigitalBrain.Testing;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration.Signals;

public sealed class SignalTelemetryAndReactsFacts(SynapseSilo silo) : IClassFixture<SynapseSilo>
{
    private const string SecretPayload = "ORLEANS_SECRET_PAYLOAD_DO_NOT_LEAK_42";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DeclarativeReacts_LazyActivatesNeverActivatedNeuronAndEmitsSafeSignalSpans()
    {
        var captured = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == SignalTelemetry.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => captured.Enqueue(activity),
        };
        ActivitySource.AddActivityListener(listener);

        using var platform = TestStamp.Kernel();
        const string Brain = "b-os09-orleans-1";
        const string Source = $"{Brain}/probe.os09.orleans.source/s1";
        const string OtherSource = $"{Brain}/probe.os09.orleans.other/o1";
        const string Reactor = $"{Brain}/probe.os09.orleans.reactor/default";

        await silo.Get<IOrleansOtherPingSource>(OtherSource).Emit(99, "ignored");
        await silo.Get<IOrleansPingSource>(Source).Emit(1, SecretPayload);

        Assert.Equal<int[]>([1], await WaitReceivedAsync(Reactor, 1));
        var activities = await WaitAckActivitiesAsync(captured, Source, Reactor);
        AssertTelemetrySpans(activities, Source, Reactor);
    }

    private async Task<int[]> WaitReceivedAsync(string reactor, int minCount)
    {
        int[] received = [];
        await AsyncWait.EventuallyAsync(async () =>
        {
            received = await silo.Get<IOrleansPingReactor>(reactor).Received();
            return received.Length >= minCount;
        }, TimeSpan.FromSeconds(20), ct: Ct);
        return received;
    }

    private static async Task<Activity[]> WaitAckActivitiesAsync(ConcurrentQueue<Activity> captured, string source, string reactor)
    {
        Activity[] activities = [];
        await AsyncWait.EventuallyAsync(() =>
        {
            activities = captured
                .Where(a => string.Equals(a.GetTagItem(SignalTelemetry.PublisherTag) as string, source, StringComparison.Ordinal)
                         || string.Equals(a.GetTagItem(SignalTelemetry.PublisherTag) as string, reactor, StringComparison.Ordinal))
                .ToArray();
            return activities.Any(a => a.OperationName == SignalTelemetry.PublishSpanName
                                    && string.Equals(a.GetTagItem(SignalTelemetry.AliasTag) as string, "probe.os09.orleans.ack", StringComparison.Ordinal));
        }, TimeSpan.FromSeconds(10), ct: Ct);
        return activities;
    }

    private static void AssertTelemetrySpans(Activity[] activities, string source, string reactor)
    {
        var publishPing = Assert.Single(activities, a =>
            a.OperationName == SignalTelemetry.PublishSpanName
            && string.Equals(a.GetTagItem(SignalTelemetry.AliasTag) as string, "probe.os09.orleans.ping", StringComparison.Ordinal));
        Assert.Equal(ActivityKind.Producer, publishPing.Kind);
        Assert.Equal(source, publishPing.GetTagItem(SignalTelemetry.PublisherTag));
        Assert.Equal(1L, publishPing.GetTagItem(SignalTelemetry.SequenceTag));

        var reactPing = Assert.Single(activities, a =>
            a.OperationName == SignalTelemetry.ReactSpanName
            && string.Equals(a.GetTagItem(SignalTelemetry.AliasTag) as string, "probe.os09.orleans.ping", StringComparison.Ordinal));
        Assert.Equal(ActivityKind.Consumer, reactPing.Kind);
        Assert.Equal(source, reactPing.GetTagItem(SignalTelemetry.PublisherTag));
        Assert.Equal(reactor, reactPing.GetTagItem(SignalTelemetry.SubscriberTag));
        var reactSeq = Assert.IsType<long>(reactPing.GetTagItem(SignalTelemetry.SequenceTag));
        Assert.Equal(2L, reactSeq);
        Assert.Equal(Causation.Address(NeuronId.Parse(source), reactSeq), reactPing.GetTagItem(SignalTelemetry.CausationIdTag));

        AssertAckSpanAndSafety(activities, source, reactor, reactSeq);
    }

    private static void AssertAckSpanAndSafety(Activity[] activities, string source, string reactor, long reactSeq)
    {
        var publishAck = Assert.Single(activities, a =>
            a.OperationName == SignalTelemetry.PublishSpanName
            && string.Equals(a.GetTagItem(SignalTelemetry.AliasTag) as string, "probe.os09.orleans.ack", StringComparison.Ordinal));
        Assert.Equal(reactor, publishAck.GetTagItem(SignalTelemetry.PublisherTag));
        Assert.Equal(1L, publishAck.GetTagItem(SignalTelemetry.SequenceTag));
        Assert.Equal(Causation.Address(NeuronId.Parse(source), reactSeq), publishAck.GetTagItem(SignalTelemetry.CausationIdTag));

        foreach (var activity in activities)
        {
            Assert.DoesNotContain(SecretPayload, activity.DisplayName, StringComparison.Ordinal);
            Assert.DoesNotContain(SecretPayload, activity.StatusDescription ?? string.Empty, StringComparison.Ordinal);
            foreach (var tag in activity.TagObjects)
            {
                Assert.DoesNotContain(SecretPayload, tag.Key, StringComparison.Ordinal);
                Assert.DoesNotContain(SecretPayload, tag.Value?.ToString() ?? string.Empty, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public async Task DeclarativeReacts_PersistsCursorAcrossDeactivationAndDoesNotSelfLoop()
    {
        using var platform = TestStamp.Kernel();
        const string Brain = "b-os09-orleans-2";
        const string Source = $"{Brain}/probe.os09.orleans.source/s2";
        const string Reactor = $"{Brain}/probe.os09.orleans.reactor/default";

        await silo.Get<IOrleansPingSource>(Source).Emit(10, "first");
        Assert.Equal<int[]>([10], await WaitReceivedAsync(Reactor, 1));

        await silo.DeactivateAll();
        await silo.Get<IOrleansPingSource>(Source).Emit(20, "second");
        Assert.Equal<int[]>([10, 20], await WaitReceivedAsync(Reactor, 2));
    }
}

[Signal("probe.os09.orleans.ping")]
public sealed record OrleansPing(int Value, string SecretBody) : Signal;

[Signal("probe.os09.orleans.ack")]
public sealed record OrleansPingAck(int Value, string SecretBody) : Signal;

public interface IOrleansPingSource
{
    Task Emit(int value, string secretBody);
}

public interface IOrleansOtherPingSource
{
    Task Emit(int value, string secretBody);
}

public interface IOrleansPingReactor
{
    Task<int[]> Received();
}

public sealed record OrleansPingState(int Last)
{
    public OrleansPingState() : this(0) { }
}

public sealed record OrleansReactorState(int[] Received)
{
    public OrleansReactorState() : this([]) { }
}

[Neuron("probe.os09.orleans.source", State = "os09-source")]
public sealed class OrleansPingSourceNeuron : Neuron<OrleansPingState>, IOrleansPingSource
{
    public Task Emit(int value, string secretBody)
        => Save(new OrleansPingState(value), new OrleansPing(value, secretBody));
}

[Neuron("probe.os09.orleans.other", State = "os09-other")]
public sealed class OrleansOtherPingSourceNeuron : Neuron<OrleansPingState>, IOrleansOtherPingSource
{
    public Task Emit(int value, string secretBody)
        => Save(new OrleansPingState(value), new OrleansPing(value, secretBody));
}

[Neuron("probe.os09.orleans.reactor", State = "os09-reactor")]
[Reacts(typeof(IOrleansPingSource), typeof(OrleansPing))]
public sealed class OrleansPingReactorNeuron : Neuron<OrleansReactorState>, IOrleansPingReactor
{
    public Task<int[]> Received() => Task.FromResult(State?.Received ?? []);

    [On]
    public Task On(OrleansPing signal)
    {
        var next = (State?.Received ?? []).Append(signal.Value).ToArray();
        return Save(new OrleansReactorState(next), new OrleansPingAck(signal.Value, signal.SecretBody));
    }
}
