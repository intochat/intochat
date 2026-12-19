using System.Collections.Concurrent;
using System.Diagnostics;
using DigitalBrain.Access;
using DigitalBrain.Kernel;
using DigitalBrain.Signals;
using DigitalBrain.Testing;

namespace DigitalBrain.Tests.Unit.Kernel;

public sealed class SignalTelemetryAndReactsFacts
{
    private const string SecretPayload = "SECRET_PAYLOAD_DO_NOT_LEAK_9f8e7d";

    [Fact]
    public async Task SignalTelemetry_EmitsPublishAndReactSpansWithSafeMetadataAndNeverLeaksPayload()
    {
        var captured = new ConcurrentQueue<Activity>();
        using var listener = StartTelemetryListener(captured);
        await using var os = TestOS.Local();
        os.Register<PingSourceNeuron>();
        os.Register<DeclarativePingReactorNeuron>();

        var brain = new BrainId("b-telemetry");
        var sourceId = new NeuronId(brain, "probe.os09.source", "s1");
        var reactorId = new NeuronId(brain, "probe.os09.reactor", "default");
        using (((ICallerCarrier)os.Callers).Enter(Caller.OfKernel(brain)))
        {
            await os.Get<IPingSource>(sourceId).Emit(42, SecretPayload);
            await os.Idle();
        }

        var activities = captured
            .Where(a => string.Equals(a.GetTagItem(SignalTelemetry.PublisherTag) as string, sourceId.ToString(), StringComparison.Ordinal)
                     || string.Equals(a.GetTagItem(SignalTelemetry.PublisherTag) as string, reactorId.ToString(), StringComparison.Ordinal))
            .ToArray();
        AssertTelemetrySpans(activities, sourceId, reactorId);
        AssertNoPayloadLeaks(activities);
    }

    private static ActivityListener StartTelemetryListener(ConcurrentQueue<Activity> captured)
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == SignalTelemetry.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => captured.Enqueue(activity),
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    private static void AssertTelemetrySpans(Activity[] activities, NeuronId sourceId, NeuronId reactorId)
    {
        var publishPing = Assert.Single(activities, a =>
            a.OperationName == SignalTelemetry.PublishSpanName
            && string.Equals(a.GetTagItem(SignalTelemetry.AliasTag) as string, "probe.telemetry.ping", StringComparison.Ordinal));
        Assert.Equal(ActivityKind.Producer, publishPing.Kind);
        Assert.Equal(sourceId.ToString(), publishPing.GetTagItem(SignalTelemetry.PublisherTag));
        Assert.Equal(1L, publishPing.GetTagItem(SignalTelemetry.SequenceTag));
        Assert.Null(publishPing.GetTagItem(SignalTelemetry.SubscriberTag));

        var reactPing = Assert.Single(activities, a =>
            a.OperationName == SignalTelemetry.ReactSpanName
            && string.Equals(a.GetTagItem(SignalTelemetry.AliasTag) as string, "probe.telemetry.ping", StringComparison.Ordinal));
        Assert.Equal(ActivityKind.Consumer, reactPing.Kind);
        Assert.Equal(sourceId.ToString(), reactPing.GetTagItem(SignalTelemetry.PublisherTag));
        Assert.Equal(reactorId.ToString(), reactPing.GetTagItem(SignalTelemetry.SubscriberTag));
        Assert.Equal(1L, reactPing.GetTagItem(SignalTelemetry.SequenceTag));
        Assert.Equal(Causation.Address(sourceId, 1), reactPing.GetTagItem(SignalTelemetry.CausationIdTag));

        var publishPong = Assert.Single(activities, a =>
            a.OperationName == SignalTelemetry.PublishSpanName
            && string.Equals(a.GetTagItem(SignalTelemetry.AliasTag) as string, "probe.telemetry.pong", StringComparison.Ordinal));
        Assert.Equal(reactorId.ToString(), publishPong.GetTagItem(SignalTelemetry.PublisherTag));
        Assert.Equal(1L, publishPong.GetTagItem(SignalTelemetry.SequenceTag));
        Assert.Equal(Causation.Address(sourceId, 1), publishPong.GetTagItem(SignalTelemetry.CausationIdTag));
    }

    private static void AssertNoPayloadLeaks(Activity[] activities)
    {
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
    public async Task SignalTelemetry_ReactionFailureRecordsErrorTypeOnlyAndNeverLeaksExceptionMessage()
    {
        var captured = new ConcurrentQueue<Activity>();
        using var listener = StartTelemetryListener(captured);
        await using var os = TestOS.Local();
        os.Register<PingSourceNeuron>();
        os.Register<FailingReactorNeuron>();

        var brain = new BrainId("b-telemetry-fail");
        var sourceId = new NeuronId(brain, "probe.os09.source", "s1");
        using (((ICallerCarrier)os.Callers).Enter(Caller.OfKernel(brain)))
        {
            await os.Get<IPingSource>(sourceId).Emit(7, SecretPayload);
            await os.Idle();
        }

        var failedReacts = captured.Where(a =>
            a.OperationName == SignalTelemetry.ReactSpanName
            && string.Equals(a.GetTagItem(SignalTelemetry.PublisherTag) as string, sourceId.ToString(), StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(failedReacts);
        Assert.All(failedReacts, failedReact =>
        {
            Assert.Equal(ActivityStatusCode.Error, failedReact.Status);
            Assert.Equal(nameof(InvalidOperationException), failedReact.StatusDescription);
            Assert.DoesNotContain(SecretPayload, failedReact.StatusDescription ?? string.Empty, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task DeclarativeReacts_LazyActivatesNeverActivatedNeuron_FiltersSource_AndSurvivesRestart()
    {
        await using var os = TestOS.Local();
        os.Register<PingSourceNeuron>();
        os.Register<OtherPingSourceNeuron>();
        os.Register<DeclarativePingReactorNeuron>();

        var brain = new BrainId("b-reacts");
        var sourceId = new NeuronId(brain, "probe.os09.source", "s1");
        var otherSourceId = new NeuronId(brain, "probe.os09.other-source", "o1");
        var reactorId = new NeuronId(brain, "probe.os09.reactor", "default");
        Assert.False(os.IsActive(reactorId));

        using (((ICallerCarrier)os.Callers).Enter(Caller.OfKernel(brain)))
        {
            await AssertDeclarativeReactsFilterAndRestartAsync(os, sourceId, otherSourceId, reactorId);
        }
    }

    private static async Task AssertDeclarativeReactsFilterAndRestartAsync(TestOS os, NeuronId sourceId, NeuronId otherSourceId, NeuronId reactorId)
    {
        await os.Get<IOtherPingSource>(otherSourceId).Emit(99, "ignored");
        await os.Idle();
        Assert.False(os.IsActive(reactorId));

        await os.Get<IPingSource>(sourceId).Emit(1, "first");
        await os.Idle();
        Assert.True(os.IsActive(reactorId));
        Assert.Equal<int[]>([1], await os.Get<IPingReactor>(reactorId).Received());

        await os.Restart();
        Assert.False(os.IsActive(reactorId));
        await os.Get<IPingSource>(sourceId).Emit(2, "second");
        await os.Idle();
        Assert.Equal<int[]>([1, 2], await os.Get<IPingReactor>(reactorId).Received());
    }

    [Fact]
    public async Task DeclarativeReacts_NeverSelfLoopsWhenSubscriberEmitsSameSignalType()
    {
        await using var os = TestOS.Local();
        os.Register<PingSourceNeuron>();
        os.Register<SelfEmittingReactorNeuron>();

        var brain = new BrainId("b-noloop");
        var sourceId = new NeuronId(brain, "probe.os09.source", "s1");
        var selfEmitterId = new NeuronId(brain, "probe.os09.self-emitter", "default");

        using (((ICallerCarrier)os.Callers).Enter(Caller.OfKernel(brain)))
        {
            await os.Get<IPingSource>(sourceId).Emit(5, "once");
            await os.Idle();
            var received = await os.Get<IPingReactor>(selfEmitterId).Received();
            Assert.Equal([5], received);
        }
    }
}
