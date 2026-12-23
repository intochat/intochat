using DigitalBrain.Engine;
using DigitalBrain.Testing;

namespace DigitalBrain.Tests;

public sealed class PropagationAndStreamsFacts
{
    private sealed record PingSignal(string Key) : Signal;
    private sealed record PongSignal(string Key) : Signal;
    private sealed record BranchDoneSignal(string Tag) : Signal;
    private sealed record OutputSignal(string Origin) : Signal;

    [Fact]
    public async Task AskAndPropagateArePureAndDeterministicUntilLearnAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = TestBrainHost.Create("purity");
        var neuronId = new NeuronId(host.Brain.Id, "echo", "1");
        await host.Brain.MountAsync(new DelegateNeuron(neuronId, static s => s is PingSignal p ? [new PongSignal(p.Key)] : []), ct);
        await host.Brain.ConnectAsync(new WeightedSynapse(new SynapseId("s:1"), NeuronTarget.All, neuronId, 0.8f, isPlastic: true), ct);

        var req = new PingSignal("det");
        var reply1 = await host.Brain.AskAsync<PongSignal>(req, ct);
        var reply2 = await host.Brain.AskAsync<PongSignal>(req, ct);
        Assert.Equal(reply1, reply2);

        var wave1 = await host.PropagateAndRecordAsync(req, ct);
        var wave2 = await host.PropagateAndRecordAsync(req, ct);
        Assert.Equal(wave1, wave2);

        await host.Brain.LearnAsync(reply1.Cause, Outcome.Success, ct);
        await host.Brain.AssertPersonalDeltaPositiveAsync(new SynapseId("s:1"), ct);
    }

    [Fact]
    public async Task AskAsyncIgnoresSeedSignalWhenNoNeuronResponds()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = TestBrainHost.Create("ask-no-seed");
        _ = await Assert.ThrowsAsync<InvalidOperationException>(
            () => host.Brain.AskAsync<PingSignal>(new PingSignal("orphan"), ct).AsTask());
    }

    [Fact]
    public async Task EarlyBreakOnPropagateAsyncStillDrainsDownstreamHops()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = TestBrainHost.Create("early-break");
        var n1 = new DelegateNeuron(new NeuronId(host.Brain.Id, "n", "1"), static s => s is PingSignal p ? [new PongSignal(p.Key)] : []);
        var n2 = new DelegateNeuron(new NeuronId(host.Brain.Id, "n", "2"), static s => s is PongSignal p ? [new BranchDoneSignal(p.Key)] : []);
        await host.Brain.MountAsync(n1, ct);
        await host.Brain.MountAsync(n2, ct);
        await host.Brain.ConnectAsync(WeightedSynapse.For<PingSignal>(new SynapseId("e:1"), NeuronTarget.All, n1.Id, 0.9f), ct);
        await host.Brain.ConnectAsync(WeightedSynapse.For<PongSignal>(new SynapseId("e:2"), n1.Id, n2.Id, 0.9f), ct);

        await foreach (var impulse in host.Brain.PropagateAsync(new PingSignal("go"), ct))
        {
            if (impulse.Source is null) { break; }
        }

        Assert.Equal(1, n1.ActivationCount);
        Assert.Equal(1, n2.ActivationCount);
    }

    [Fact]
    public async Task MultiNeuronFrontierExecutesConcurrentlyInDeterministicOrder()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = TestBrainHost.Create("concurrent-frontier");
        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrived = 0;

        var nA = CreateBarrierNeuron(new NeuronId(host.Brain.Id, "worker", "a"), "a", barrier, () => Interlocked.Increment(ref arrived));
        var nB = CreateBarrierNeuron(new NeuronId(host.Brain.Id, "worker", "b"), "b", barrier, () => Interlocked.Increment(ref arrived));
        await host.Brain.MountAsync(nA, ct);
        await host.Brain.MountAsync(nB, ct);
        await host.Brain.ConnectAsync(WeightedSynapse.For<PingSignal>(new SynapseId("c:a"), NeuronTarget.All, nA.Id, 0.8f), ct);
        await host.Brain.ConnectAsync(WeightedSynapse.For<PingSignal>(new SynapseId("c:b"), NeuronTarget.All, nB.Id, 0.8f), ct);

        var wave = await host.PropagateAndRecordAsync(new PingSignal("par"), ct);
        var emitted = wave.Where(static i => i.Source is not null).Select(static i => ((BranchDoneSignal)i.Signal).Tag).ToArray();
        Assert.Equal(["a", "b"], emitted);
    }

    [Fact]
    public async Task InMemoryNeuronRuntimeSerializesTurnsAndSupportsReplaceOnRemount()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var runtime = new InMemoryNeuronRuntime();
        var id = new NeuronId(new BrainId("rt"), "node", "1");
        var active = 0;
        var maxConcurrent = 0;

        await runtime.MountAsync(new DelegateNeuron(id, async (signals, token) =>
        {
            var cur = Interlocked.Increment(ref active);
            maxConcurrent = Math.Max(maxConcurrent, cur);
            await Task.Delay(15, token);
            _ = Interlocked.Decrement(ref active);
            return [new PongSignal("v1")];
        }), ct);

        var t1 = runtime.ExecuteAsync(id, new ReadOnlyMemory<Signal>([new PingSignal("1")]), ct).AsTask();
        var t2 = runtime.ExecuteAsync(id, new ReadOnlyMemory<Signal>([new PingSignal("2")]), ct).AsTask();
        _ = await Task.WhenAll(t1, t2);
        Assert.Equal(1, maxConcurrent);

        Assert.True(await runtime.UnmountAsync(id, ct));
        await runtime.MountAsync(new DelegateNeuron(id, static _ => [new PongSignal("v2")]), ct);
        var replaced = await runtime.ExecuteAsync(id, new ReadOnlyMemory<Signal>([new PingSignal("3")]), ct);
        Assert.Equal("v2", ((PongSignal)replaced[0]).Key);
    }

    [Fact]
    public async Task BrainNeuronForwardsSignalsAndPropagatesLearningCredit()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var child = new Brain(new BrainId("child-brain"));
        await using var parent = new Brain(new BrainId("parent-brain"));

        var inner = new DelegateNeuron(new NeuronId(child.Id, "worker", "inner"), static s => s is PingSignal p ? [new PongSignal(p.Key)] : []);
        await child.MountAsync(inner, ct);
        await child.ConnectAsync(WeightedSynapse.Plastic<PingSignal>(new SynapseId("inner:1"), NeuronTarget.All, inner.Id, 0.55f), ct);

        var nested = new BrainNeuron(new NeuronId(parent.Id, "sub", "child"), child);
        await parent.MountAsync(nested, ct);
        await parent.ConnectAsync(WeightedSynapse.Plastic<PingSignal>(new SynapseId("outer:1"), NeuronTarget.All, nested.Id, 0.65f), ct);

        var reply = await parent.AskAsync<PongSignal>(new PingSignal("nested"), ct);
        Assert.Equal("nested", reply.Signal.Key);

        await parent.LearnAsync(reply.Cause, Outcome.Success, ct);
        await parent.AssertPersonalDeltaPositiveAsync(new SynapseId("outer:1"), ct);
        await child.AssertPersonalDeltaPositiveAsync(new SynapseId("inner:1"), ct);
    }

    [Fact]
    public async Task BrainWideNeuronIdTypeAndInstanceStreamsCoexistCleanly()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = TestBrainHost.Create("stream-coexist");
        var alpha = new DelegateNeuron(new NeuronId(host.Brain.Id, "alpha", "1"), static _ => [new OutputSignal("alpha")]);
        var beta = new DelegateNeuron(new NeuronId(host.Brain.Id, "beta", "1"), static _ => [new OutputSignal("beta")]);
        await host.Brain.MountAsync(alpha, ct);
        await host.Brain.MountAsync(beta, ct);
        await host.Brain.ConnectAsync(new WeightedSynapse(new SynapseId("s:a"), NeuronTarget.All, alpha.Id, 0.9f), ct);
        await host.Brain.ConnectAsync(new WeightedSynapse(new SynapseId("s:b"), NeuronTarget.All, beta.Id, 0.9f), ct);

        using var subCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var allTask = CollectAsync(host.Brain.On<OutputSignal>(subCts.Token), 2);
        var byIdTask = CollectAsync(host.Brain.On<OutputSignal>(alpha.Id, subCts.Token), 1);
        var byTypeTask = CollectAsync(host.Brain.On<OutputSignal>(NeuronTarget.OfType("beta"), subCts.Token), 1);
        var byInstanceTask = CollectAsync(host.Brain.On<OutputSignal>(alpha, subCts.Token), 1);

        _ = await host.Brain.SendAsync(new PingSignal("go"), ct);
        var timeout = TimeSpan.FromSeconds(5);
        Assert.Equal(2, (await allTask.WaitAsync(timeout, ct)).Count);
        Assert.Equal("alpha", Assert.Single(await byIdTask.WaitAsync(timeout, ct)).Signal.Origin);
        Assert.Equal("beta", Assert.Single(await byTypeTask.WaitAsync(timeout, ct)).Signal.Origin);
        Assert.Equal("alpha", Assert.Single(await byInstanceTask.WaitAsync(timeout, ct)).Signal.Origin);
        subCts.Cancel();
    }

    private static DelegateNeuron CreateBarrierNeuron(NeuronId id, string tag, TaskCompletionSource barrier, Func<int> onArrive)
        => new(id, async (signals, ct) =>
        {
            if (onArrive() == 2) { _ = barrier.TrySetResult(); }
            await barrier.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            return [new BranchDoneSignal(tag)];
        });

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
