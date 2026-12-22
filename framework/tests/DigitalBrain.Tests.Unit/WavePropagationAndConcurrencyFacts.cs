using DigitalBrain.Engine;
using DigitalBrain.Engine.Runtime;
using DigitalBrain.Engine.Synapses;
using DigitalBrain.Testing;
using Xunit;

namespace DigitalBrain.Tests.Unit;

public sealed class WavePropagationAndConcurrencyFacts
{
    private sealed record PingSignal(string Key) : Signal;
    private sealed record PongSignal(string Key) : Signal;
    private sealed record BranchDoneSignal(string Tag) : Signal;

    [Fact]
    public async Task AskAndPropagateArePureAndDeterministicUntilLearnAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = TestBrainHost.Create("purity");
        var neuronId = new NeuronId(host.Brain.Id, "echo", "1");
        await host.Brain.MountAsync(new DelegateNeuron(neuronId, static s => s is PingSignal p ? [new PongSignal(p.Key)] : []), ct);
        await host.Brain.ConnectAsync(new WeightedSynapse(new SynapseId("s:1"), NeuronTarget.All, NeuronTarget.Of(neuronId), 0.8f, isPlastic: true), ct);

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
        await host.Brain.ConnectAsync(new WeightedSynapse(new SynapseId("e:1"), NeuronTarget.All, NeuronTarget.Of(n1.Id), 0.9f, signalType: SignalTypes.Of<PingSignal>()), ct);
        await host.Brain.ConnectAsync(new WeightedSynapse(new SynapseId("e:2"), NeuronTarget.Of(n1.Id), NeuronTarget.Of(n2.Id), 0.9f, signalType: SignalTypes.Of<PongSignal>()), ct);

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
        await host.Brain.ConnectAsync(new WeightedSynapse(new SynapseId("c:a"), NeuronTarget.All, NeuronTarget.Of(nA.Id), 0.8f, signalType: SignalTypes.Of<PingSignal>()), ct);
        await host.Brain.ConnectAsync(new WeightedSynapse(new SynapseId("c:b"), NeuronTarget.All, NeuronTarget.Of(nB.Id), 0.8f, signalType: SignalTypes.Of<PingSignal>()), ct);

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

    private static DelegateNeuron CreateBarrierNeuron(NeuronId id, string tag, TaskCompletionSource barrier, Func<int> onArrive)
        => new(id, async (signals, ct) =>
        {
            if (onArrive() == 2) { _ = barrier.TrySetResult(); }
            await barrier.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            return [new BranchDoneSignal(tag)];
        });
}
