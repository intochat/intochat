using System.Runtime.CompilerServices;
using DigitalBrain.Neurons;
using DigitalBrain.Streams;
using Xunit;

namespace DigitalBrain.Tests.Unit;

public sealed class SignalStreamFacts
{
    [Fact]
    public async Task DurableCursorResumesWithoutLossAndWaitBackpressureDeliversAll()
    {
        var ct = TestContext.Current.CancellationToken;
        var options = InMemorySignalStreamOptions.Default with { MaxRetainedPerTopic = 64, SubscriberBufferCapacity = 16, BackpressureMode = StreamBackpressureMode.Wait };
        await using var stream = new InMemorySignalStream(options);
        var topic = new SignalStreamTopic(new BrainId("stream-brain"), SignalTypes.Of<PingSignal>());
        const string subId = "consumer-1";

        var cursor1 = await stream.AppendAsync(topic, CreateEnvelope("m1"), ct);
        _ = await stream.AppendAsync(topic, CreateEnvelope("m2"), ct);
        _ = await stream.AppendAsync(topic, CreateEnvelope("m3"), ct);

        await stream.CommitCursorAsync(topic, subId, cursor1, ct);
        Assert.Equal(cursor1, await stream.GetCommittedCursorAsync(topic, subId, ct));

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(5));
        var resumed = new List<string>();
        await foreach (var item in stream.ReadAsync(topic, subId, ct: cts.Token))
        {
            resumed.Add(((PingSignal)item.Envelope.Payload).Label);
            if (resumed.Count == 2) { break; }
        }

        Assert.Equal(["m2", "m3"], resumed);
    }

    [Fact]
    public async Task ExplicitResumeAfterCursorReplaysOnlyLaterSignals()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var stream = new InMemorySignalStream();
        var topic = new SignalStreamTopic(new BrainId("replay-brain"), SignalTypes.Of<PingSignal>());

        var c1 = await stream.AppendAsync(topic, CreateEnvelope("first"), ct);
        _ = await stream.AppendAsync(topic, CreateEnvelope("second"), ct);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(5));
        var labels = new List<string>();
        await foreach (var item in stream.ReadAsync(topic, resumeAfterCursor: c1, ct: cts.Token))
        {
            labels.Add(((PingSignal)item.Envelope.Payload).Label);
            break;
        }

        Assert.Equal(["second"], labels);
    }

    [Fact]
    public async Task SlowSubscriberDoesNotBlockFastSubscriber()
    {
        var ct = TestContext.Current.CancellationToken;
        var options = InMemorySignalStreamOptions.Default with { SubscriberBufferCapacity = 1, BackpressureMode = StreamBackpressureMode.Wait };
        await using var stream = new InMemorySignalStream(options);
        var topic = new SignalStreamTopic(new BrainId("slow-fast-brain"), SignalTypes.Of<PingSignal>());
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(5));

        await using var slow = stream.ReadAsync(topic, ct: cts.Token).GetAsyncEnumerator(cts.Token);
        await using var fast = stream.ReadAsync(topic, ct: cts.Token).GetAsyncEnumerator(cts.Token);
        var slowFirst = slow.MoveNextAsync().AsTask();
        var fastFirst = fast.MoveNextAsync().AsTask();
        _ = await stream.AppendAsync(topic, CreateEnvelope("m1"), cts.Token);
        Assert.True(await slowFirst);
        Assert.True(await fastFirst);

        _ = await stream.AppendAsync(topic, CreateEnvelope("m2"), cts.Token);
        Assert.True(await fast.MoveNextAsync());

        var blockedAppend = stream.AppendAsync(topic, CreateEnvelope("m3"), cts.Token).AsTask();
        Assert.True(await fast.MoveNextAsync());
        Assert.Equal("m3", ((PingSignal)fast.Current.Envelope.Payload).Label);
        Assert.False(blockedAppend.IsCompleted);

        Assert.True(await slow.MoveNextAsync());
        _ = await blockedAppend;
        Assert.True(await slow.MoveNextAsync());
    }

    [Fact]
    public async Task ConcurrentMountAsyncDeactivatesReplacedNeuronWithoutLeaking()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var runtime = new InMemoryNeuronRuntime();
        var id = new NeuronId(new BrainId("mount-race"), "worker", "n1");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = new LifecycleProbeNeuron(id, entered, gate);
        var second = new LifecycleProbeNeuron(id);

        var mount1 = runtime.MountAsync(first, ct).AsTask();
        await entered.Task.WaitAsync(ct);
        var mount2 = runtime.MountAsync(second, ct).AsTask();
        _ = gate.TrySetResult();
        await Task.WhenAll(mount1, mount2);

        await foreach (var _ in runtime.DispatchAsync(id, [CreateEnvelope("ping")], ct)) { }

        Assert.Equal(1, first.ActivatedCount);
        Assert.Equal(1, first.DeactivatedCount);
        Assert.Equal(0, first.ReactCount);
        Assert.Equal(1, second.ActivatedCount);
        Assert.Equal(0, second.DeactivatedCount);
        Assert.Equal(1, second.ReactCount);

        await runtime.DisposeAsync();
        Assert.Equal(1, second.DeactivatedCount);
    }

    private static SignalEnvelope CreateEnvelope(string label)
        => new(Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N"), null, DateTimeOffset.UtcNow, null, new PingSignal(label));

    private sealed class LifecycleProbeNeuron(
        NeuronId id,
        TaskCompletionSource? entered = null,
        TaskCompletionSource? gate = null) : NeuronBase(id)
    {
        public int ActivatedCount { get; private set; }

        public int DeactivatedCount { get; private set; }

        public int ReactCount { get; private set; }

        public override async ValueTask OnActivatedAsync(CancellationToken ct = default)
        {
            ActivatedCount++;
            _ = entered?.TrySetResult();
            if (gate is not null) { await gate.Task.WaitAsync(ct); }
        }

        public override ValueTask OnDeactivatedAsync(CancellationToken ct = default)
        {
            DeactivatedCount++;
            return ValueTask.CompletedTask;
        }

        public override async IAsyncEnumerable<Signal> ReactAsync(
            IReadOnlyList<SignalEnvelope> stimuli,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            ReactCount++;
            await Task.CompletedTask;
            yield break;
        }
    }
}
