using DigitalBrain.Engine.Synapses;
using DigitalBrain.Testing;
using Xunit;

namespace DigitalBrain.Tests.Unit;

public sealed class SignalStreamFacts
{
    private sealed record TriggerSignal(string Value) : Signal;
    private sealed record OutputSignal(string Origin) : Signal;

    [Fact]
    public async Task BrainWideNeuronIdTypeAndInstanceStreamsCoexistCleanly()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = TestBrainHost.Create("stream-coexist");
        var alpha = new DelegateNeuron(new NeuronId(host.Brain.Id, "alpha", "1"), static _ => [new OutputSignal("alpha")]);
        var beta = new DelegateNeuron(new NeuronId(host.Brain.Id, "beta", "1"), static _ => [new OutputSignal("beta")]);
        await host.Brain.MountAsync(alpha, ct);
        await host.Brain.MountAsync(beta, ct);
        await host.Brain.ConnectAsync(new WeightedSynapse(new SynapseId("s:a"), NeuronTarget.All, NeuronTarget.Of(alpha.Id), 0.9f), ct);
        await host.Brain.ConnectAsync(new WeightedSynapse(new SynapseId("s:b"), NeuronTarget.All, NeuronTarget.Of(beta.Id), 0.9f), ct);

        using var subCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var allTask = CollectAsync(host.Brain.On<OutputSignal>(subCts.Token), 2);
        var byIdTask = CollectAsync(host.Brain.On<OutputSignal>(alpha.Id, subCts.Token), 1);
        var byTypeTask = CollectAsync(host.Brain.On<OutputSignal>(NeuronTarget.OfType("beta"), subCts.Token), 1);
        var byInstanceTask = CollectAsync(host.Brain.On<OutputSignal>(alpha, subCts.Token), 1);

        _ = await host.Brain.SendAsync(new TriggerSignal("go"), ct);
        await AssertStreamsAsync(allTask, byIdTask, byTypeTask, byInstanceTask, ct);
        subCts.Cancel();
    }

    private static async Task AssertStreamsAsync(
        Task<List<Impulse<OutputSignal>>> allTask,
        Task<List<Impulse<OutputSignal>>> byIdTask,
        Task<List<Impulse<OutputSignal>>> byTypeTask,
        Task<List<Impulse<OutputSignal>>> byInstanceTask,
        CancellationToken ct)
    {
        var timeout = TimeSpan.FromSeconds(5);
        Assert.Equal(2, (await allTask.WaitAsync(timeout, ct)).Count);
        Assert.Equal("alpha", Assert.Single(await byIdTask.WaitAsync(timeout, ct)).Signal.Origin);
        Assert.Equal("beta", Assert.Single(await byTypeTask.WaitAsync(timeout, ct)).Signal.Origin);
        Assert.Equal("alpha", Assert.Single(await byInstanceTask.WaitAsync(timeout, ct)).Signal.Origin);
    }

    private static async Task<List<Impulse<OutputSignal>>> CollectAsync(
        IAsyncEnumerable<Impulse<OutputSignal>> stream,
        int expectedCount)
    {
        var items = new List<Impulse<OutputSignal>>(expectedCount);
        await foreach (var item in stream)
        {
            items.Add(item);
            if (items.Count >= expectedCount) { break; }
        }

        return items;
    }
}
