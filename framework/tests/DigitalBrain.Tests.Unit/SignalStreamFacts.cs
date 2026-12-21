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
        var config = new BrainStreamConfig(MaxRetainedSignalsPerTopic: 64, SubscriberBufferCapacity: 16, BackpressureMode: StreamBackpressureMode.Wait);
        await using var stream = new InMemorySignalStream(config);
        var topic = new SignalStreamTopic(new BrainId("stream-brain"), SignalTypeId.Of<PingSignal>());
        var subId = new SubscriptionId("consumer-1");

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
    public async Task EphemeralSignalsAreNotRetainedForReplay()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var stream = new InMemorySignalStream();
        var topic = new SignalStreamTopic(new BrainId("ephemeral-brain"), SynapseVetoed.ContractId);
        var veto = new SynapseVetoed(
            new SynapseId("v1"),
            new NeuronId(new BrainId("ephemeral-brain"), new NeuronType("t"), new NeuronKey("k")),
            CausalTraceId.NewUnique(),
            SignalId.NewUnique(),
            null,
            "blocked");

        _ = await stream.AppendAsync(topic, new SignalEnvelope(SignalId.NewUnique(), veto.TraceId, null, DateTimeOffset.UtcNow, null, veto), ct);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromMilliseconds(150));
        var count = 0;
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in stream.ReadAsync(topic, ct: cts.Token)) { count++; }
        });
        Assert.Equal(0, count);
    }

    private static SignalEnvelope CreateEnvelope(string label)
        => new(SignalId.NewUnique(), CausalTraceId.NewUnique(), null, DateTimeOffset.UtcNow, null, new PingSignal(label));
}
