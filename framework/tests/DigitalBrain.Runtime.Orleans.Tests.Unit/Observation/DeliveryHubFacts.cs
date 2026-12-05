using DigitalBrain.Kernel;

namespace DigitalBrain.Runtime.Orleans.Tests.Unit.Observation;

public sealed class DeliveryHubFacts
{
    [Fact]
    public async Task ListenReceivesSubsequentDeliveriesForMatchingBrainOnly()
    {
        var ct = TestContext.Current.CancellationToken;
        var hub = new DeliveryHub();

        await using var stream = hub.Listen("owner", ct).GetAsyncEnumerator(ct);
        var moveTask = stream.MoveNextAsync().AsTask();

        hub.Publish("other", new SignalDelivery("other/a/1", "other/b/1", "sig.ignored", 1));
        Assert.False(moveTask.IsCompleted);

        var expected = new SignalDelivery("owner/a/1", "owner/b/1", "sig.matched", 7);
        hub.Publish("owner", expected);

        Assert.True(await moveTask.WaitAsync(ct));
        Assert.Equal(expected, stream.Current);
    }
}
