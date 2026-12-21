using DigitalBrain.Configuration;
using DigitalBrain.Streams;
using Xunit;

namespace DigitalBrain.Tests.Unit;

public sealed class SignalStreamFacts
{
    [Fact]
    public async Task DurableCursorResumesWithoutLossAndWaitBackpressureDeliversAll()
    {
        var ct = TestContext.Current.CancellationToken;
        var config = BrainConfig.Default with { MaxRetainedSignalsPerTopic = 64, SubscriberBufferCapacity = 16, BackpressureMode = StreamBackpressureMode.Wait };
        await using var stream = new InMemorySignalStream(config);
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

    private static SignalEnvelope CreateEnvelope(string label)
        => new(Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N"), null, DateTimeOffset.UtcNow, null, new PingSignal(label));
}
